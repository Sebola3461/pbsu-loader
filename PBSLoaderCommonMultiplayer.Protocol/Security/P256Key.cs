using System;
using System.Formats.Asn1;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace PBSLoaderCommonMultiplayer.Protocol.Security
{
    /// <summary>
    /// ECDSA P-256 por dois caminhos. Primeiro o ECDsa do .NET, como o mod sempre fez. Se ele falhar no Windows (no
    /// Wine/Proton a ncrypt.dll não cria, não importa e não exporta essas chaves: 0x80090029), tenta pela bcrypt.dll.
    /// Nos dois, o arquivo de chave é PKCS#8 e as assinaturas são r||s de 64 bytes.
    /// </summary>
    sealed class P256Key : IDisposable
    {
        const int Coordinate = 32;
        const int PublicMagic = 0x31534345;  // BCRYPT_ECDSA_PUBLIC_P256_MAGIC  ("ECS1")
        const int PrivateMagic = 0x32534345; // BCRYPT_ECDSA_PRIVATE_P256_MAGIC ("ECS2")
        const int InvalidSignature = unchecked((int)0xC000A000);
        const string PublicBlob = "ECCPUBLICBLOB";
        const string PrivateBlob = "ECCPRIVATEBLOB";
        const string EcPublicKeyOid = "1.2.840.10045.2.1";
        const string Prime256v1Oid = "1.2.840.10045.3.1.7";

        static readonly object AlgorithmGate = new object();
        static IntPtr _algorithm;

        // Só muda no Windows, quando um caminho falha e o outro dá certo com os mesmos dados: daí em diante o que
        // funcionou vai primeiro, e o outro continua como reserva.
        static volatile bool _bcryptFirst;

        readonly ECDsa? _managed;
        readonly KeyHandle? _handle;

        P256Key(ECDsa managed) => _managed = managed;
        P256Key(KeyHandle handle) => _handle = handle;

        public static P256Key Generate()
        {
            bool bcrypt = _bcryptFirst;
            try
            {
                return GenerateWith(bcrypt);
            }
            catch (Exception first) when (OperatingSystem.IsWindows())
            {
                try
                {
                    P256Key key = GenerateWith(!bcrypt);
                    _bcryptFirst = !bcrypt;
                    return key;
                }
                catch (Exception second)
                {
                    throw BothFailed(bcrypt, first, second);
                }
            }
        }

        /// <summary>Chave privada PKCS#8 inteira; <see cref="CryptographicException"/> se não for ECDSA P-256.</summary>
        public static P256Key ImportPkcs8(ReadOnlySpan<byte> pkcs8)
        {
            bool bcrypt = _bcryptFirst;
            try
            {
                return ImportWith(bcrypt, pkcs8);
            }
            catch (Exception first) when (OperatingSystem.IsWindows())
            {
                try
                {
                    P256Key key = ImportWith(!bcrypt, pkcs8);
                    _bcryptFirst = !bcrypt;
                    return key;
                }
                catch (Exception second)
                {
                    throw BothFailed(bcrypt, first, second);
                }
            }
        }

        static P256Key GenerateWith(bool bcrypt) =>
            Checked(bcrypt ? GenerateBcrypt() : new P256Key(ECDsa.Create(ECCurve.NamedCurves.nistP256)), exportPrivate: true);

        static P256Key ImportWith(bool bcrypt, ReadOnlySpan<byte> pkcs8) =>
            Checked(bcrypt ? ImportBcrypt(pkcs8) : ImportDotNet(pkcs8), exportPrivate: false);

        static CryptographicException BothFailed(bool bcryptWasFirst, Exception first, Exception second)
        {
            (Exception dotNet, Exception bcrypt) = bcryptWasFirst ? (second, first) : (first, second);
            return new CryptographicException(
                $"os dois métodos falharam. .NET: {dotNet.Message} (0x{dotNet.HResult:X8}); " +
                $"bcrypt: {bcrypt.Message} (0x{bcrypt.HResult:X8})",
                new AggregateException(dotNet, bcrypt));
        }

        /// <summary>
        /// Usa a chave antes de entregá-la: se ela só fosse falhar depois, o outro caminho ainda pode ser tentado. Também
        /// recusa um arquivo cuja parte secreta não combina com a pública, que a bcrypt do Wine importa sem reclamar.
        /// </summary>
        static P256Key Checked(P256Key key, bool exportPrivate)
        {
            try
            {
                if (exportPrivate) CryptographicOperations.ZeroMemory(key.ExportPkcs8());
                var data = new byte[1];
                if (!VerifyData(key.ExportPublicKey(), data, key.SignData(data)))
                    throw new CryptographicException("a parte secreta e a pública da chave não combinam");
                return key;
            }
            catch
            {
                key.Dispose();
                throw;
            }
        }

        static P256Key GenerateBcrypt()
        {
            Check(BCryptGenerateKeyPair(Algorithm(), out KeyHandle handle, 256, 0));
            int status = BCryptFinalizeKeyPair(handle, 0);
            if (status != 0) handle.Dispose();
            Check(status);
            return new P256Key(handle);
        }

        static P256Key ImportDotNet(ReadOnlySpan<byte> pkcs8)
        {
            ECDsa ecdsa = ECDsa.Create();
            try
            {
                ecdsa.ImportPkcs8PrivateKey(pkcs8, out int read);
                if (read != pkcs8.Length || ecdsa.KeySize != 256) throw new CryptographicException("não é ECDSA P-256");
                return new P256Key(ecdsa);
            }
            catch
            {
                ecdsa.Dispose();
                throw;
            }
        }

        static P256Key ImportBcrypt(ReadOnlySpan<byte> pkcs8)
        {
            byte[] copy = pkcs8.ToArray();
            byte[]? blob = null;
            try
            {
                blob = PrivateBlobFromPkcs8(copy);
                return new P256Key(Import(PrivateBlob, blob));
            }
            catch (AsnContentException e)
            {
                throw new CryptographicException(e.Message, e);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(copy);
                if (blob != null) CryptographicOperations.ZeroMemory(blob);
            }
        }

        public byte[] ExportPkcs8()
        {
            if (_managed != null) return _managed.ExportPkcs8PrivateKey();

            byte[] blob = Export(PrivateBlob); // cabeçalho de 8 bytes, X, Y, D
            var inner = new AsnWriter(AsnEncodingRules.DER);
            var outer = new AsnWriter(AsnEncodingRules.DER);
            byte[]? ecPrivateKey = null;
            try
            {
                if (blob.Length != 8 + 3 * Coordinate) throw new CryptographicException("chave privada com tamanho inesperado");
                var point = new byte[1 + 2 * Coordinate];
                point[0] = 4; // ponto sem compressão
                Buffer.BlockCopy(blob, 8, point, 1, 2 * Coordinate);

                using (inner.PushSequence())
                {
                    inner.WriteInteger(1);
                    inner.WriteOctetString(blob.AsSpan(8 + 2 * Coordinate, Coordinate));
                    using (inner.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true)))
                        inner.WriteBitString(point);
                }

                using (outer.PushSequence())
                {
                    outer.WriteInteger(0);
                    using (outer.PushSequence())
                    {
                        outer.WriteObjectIdentifier(EcPublicKeyOid);
                        outer.WriteObjectIdentifier(Prime256v1Oid);
                    }
                    ecPrivateKey = inner.Encode();
                    outer.WriteOctetString(ecPrivateKey);
                }
                return outer.Encode();
            }
            finally
            {
                // Reset apaga o buffer interno do escritor, que também guarda a chave secreta
                inner.Reset();
                outer.Reset();
                if (ecPrivateKey != null) CryptographicOperations.ZeroMemory(ecPrivateKey);
                CryptographicOperations.ZeroMemory(blob);
            }
        }

        /// <summary>X e Y, 32 bytes cada.</summary>
        public byte[] ExportPublicKey()
        {
            var raw = new byte[2 * Coordinate];
            if (_managed != null)
            {
                ECParameters p = _managed.ExportParameters(includePrivateParameters: false);
                if (p.Q.X == null || p.Q.Y == null || p.Q.X.Length > Coordinate || p.Q.Y.Length > Coordinate)
                    throw new InvalidDataException("chave pública fora de P-256");
                Buffer.BlockCopy(p.Q.X, 0, raw, Coordinate - p.Q.X.Length, p.Q.X.Length);
                Buffer.BlockCopy(p.Q.Y, 0, raw, raw.Length - p.Q.Y.Length, p.Q.Y.Length);
                return raw;
            }

            byte[] blob = Export(PublicBlob);
            if (blob.Length != 8 + 2 * Coordinate) throw new InvalidDataException("chave pública fora de P-256");
            Buffer.BlockCopy(blob, 8, raw, 0, raw.Length);
            return raw;
        }

        /// <summary>SHA-256 + ECDSA, assinatura r||s.</summary>
        public byte[] SignData(byte[] data)
        {
            if (_managed != null)
                return _managed.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

            byte[] hash = SHA256.HashData(data);
            var signature = new byte[2 * Coordinate];
            Check(BCryptSignHash(_handle!, IntPtr.Zero, hash, hash.Length, signature, signature.Length, out int written, 0));
            if (written != signature.Length) throw new CryptographicException("assinatura com tamanho inesperado");
            return signature;
        }

        public static bool VerifyData(ReadOnlySpan<byte> publicKey, byte[] data, ReadOnlySpan<byte> signature)
        {
            if (publicKey.Length != 2 * Coordinate || signature.Length != 2 * Coordinate) return false;
            if (!OperatingSystem.IsWindows()) return VerifyDotNet(publicKey, data, signature);

            bool bcrypt = _bcryptFirst;
            Exception? first = null;
            try
            {
                if (VerifyWith(bcrypt, publicKey, data, signature)) return true;
                // A bcrypt separa "não confere" de erro. Já o ECDsa do .NET no Windows responde "não confere" mesmo
                // quando a falha é do sistema, então o "não" dele ainda passa pelo outro caminho.
                if (bcrypt) return false;
            }
            catch (Exception e)
            {
                first = e; // tenta o outro
            }
            try
            {
                bool valid = VerifyWith(!bcrypt, publicKey, data, signature);
                if (valid) _bcryptFirst = !bcrypt;
                return valid;
            }
            catch (Exception second) when (first != null)
            {
                throw BothFailed(bcrypt, first, second);
            }
        }

        static bool VerifyWith(bool bcrypt, ReadOnlySpan<byte> publicKey, byte[] data, ReadOnlySpan<byte> signature) =>
            bcrypt ? VerifyBcrypt(publicKey, data, signature) : VerifyDotNet(publicKey, data, signature);

        static bool VerifyDotNet(ReadOnlySpan<byte> publicKey, byte[] data, ReadOnlySpan<byte> signature)
        {
            var parameters = new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint
                {
                    X = publicKey.Slice(0, Coordinate).ToArray(),
                    Y = publicKey.Slice(Coordinate, Coordinate).ToArray(),
                },
            };
            using ECDsa verifier = ECDsa.Create(parameters);
            return verifier.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }

        static bool VerifyBcrypt(ReadOnlySpan<byte> publicKey, byte[] data, ReadOnlySpan<byte> signature)
        {
            var blob = new byte[8 + 2 * Coordinate];
            BitConverter.TryWriteBytes(blob.AsSpan(0), PublicMagic);
            BitConverter.TryWriteBytes(blob.AsSpan(4), Coordinate);
            publicKey.CopyTo(blob.AsSpan(8));
            using KeyHandle key = Import(PublicBlob, blob);
            byte[] hash = SHA256.HashData(data);
            byte[] sig = signature.ToArray();
            int status = BCryptVerifySignature(key, IntPtr.Zero, hash, hash.Length, sig, sig.Length, 0);
            if (status == InvalidSignature) return false;
            Check(status);
            return true;
        }

        public void Dispose()
        {
            _managed?.Dispose();
            _handle?.Dispose();
        }

        static byte[] PrivateBlobFromPkcs8(byte[] pkcs8)
        {
            var file = new AsnReader(pkcs8, AsnEncodingRules.BER);
            AsnReader info = file.ReadSequence();
            file.ThrowIfNotEmpty();
            if (!info.TryReadInt32(out int version) || version != 0) throw Invalid();
            AsnReader algorithm = info.ReadSequence();
            if (algorithm.ReadObjectIdentifier() != EcPublicKeyOid || algorithm.ReadObjectIdentifier() != Prime256v1Oid) throw Invalid();

            // TryReadPrimitiveOctetString aponta para dentro de "pkcs8", que quem chamou apaga: nenhuma cópia fica para trás
            if (!info.TryReadPrimitiveOctetString(out ReadOnlyMemory<byte> ecPrivateKey)) throw Invalid();
            var keyReader = new AsnReader(ecPrivateKey, AsnEncodingRules.BER);
            AsnReader key = keyReader.ReadSequence();
            keyReader.ThrowIfNotEmpty();
            if (!key.TryReadInt32(out int keyVersion) || keyVersion != 1) throw Invalid();
            if (!key.TryReadPrimitiveOctetString(out ReadOnlyMemory<byte> d) || d.Length != Coordinate) throw Invalid();
            var curveTag = new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true);
            if (key.HasData && key.PeekTag().HasSameClassAndValue(curveTag)) key.ReadEncodedValue();
            AsnReader wrapper = key.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true));
            byte[] point = wrapper.ReadBitString(out _);
            if (point.Length != 1 + 2 * Coordinate || point[0] != 4) throw Invalid();

            var blob = new byte[8 + 3 * Coordinate];
            BitConverter.TryWriteBytes(blob.AsSpan(0), PrivateMagic);
            BitConverter.TryWriteBytes(blob.AsSpan(4), Coordinate);
            Buffer.BlockCopy(point, 1, blob, 8, 2 * Coordinate);
            d.Span.CopyTo(blob.AsSpan(8 + 2 * Coordinate));
            return blob;

            static CryptographicException Invalid() => new CryptographicException("não é uma chave privada ECDSA P-256");
        }

        static IntPtr Algorithm()
        {
            lock (AlgorithmGate)
            {
                if (_algorithm == IntPtr.Zero)
                    Check(BCryptOpenAlgorithmProvider(out _algorithm, "ECDSA_P256", null, 0));
                return _algorithm;
            }
        }

        static KeyHandle Import(string type, byte[] blob)
        {
            int status = BCryptImportKeyPair(Algorithm(), IntPtr.Zero, type, out KeyHandle key, blob, blob.Length, 0);
            if (status != 0) key.Dispose();
            Check(status);
            return key;
        }

        byte[] Export(string type)
        {
            Check(BCryptExportKey(_handle!, IntPtr.Zero, type, null, 0, out int size, 0));
            var blob = new byte[size];
            Check(BCryptExportKey(_handle!, IntPtr.Zero, type, blob, blob.Length, out size, 0));
            return blob;
        }

        static void Check(int status)
        {
            if (status != 0) throw new CryptographicException($"bcrypt falhou: 0x{status:X8}");
        }

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string id, string? implementation, int flags);

        [DllImport("bcrypt.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptGenerateKeyPair(IntPtr algorithm, out KeyHandle key, int bits, int flags);

        [DllImport("bcrypt.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptFinalizeKeyPair(KeyHandle key, int flags);

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptImportKeyPair(IntPtr algorithm, IntPtr importKey, string type, out KeyHandle key, byte[] input, int length, int flags);

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptExportKey(KeyHandle key, IntPtr exportKey, string type, byte[]? output, int length, out int written, int flags);

        [DllImport("bcrypt.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptSignHash(KeyHandle key, IntPtr padding, byte[] hash, int hashLength, byte[] signature, int signatureLength, out int written, int flags);

        [DllImport("bcrypt.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptVerifySignature(KeyHandle key, IntPtr padding, byte[] hash, int hashLength, byte[] signature, int signatureLength, int flags);

        [DllImport("bcrypt.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptDestroyKey(IntPtr key);

        /// <summary>Destrói a chave nativa mesmo sem Dispose, e nunca enquanto uma chamada ainda a usa.</summary>
        sealed class KeyHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public KeyHandle() : base(ownsHandle: true) { }

            protected override bool ReleaseHandle() => BCryptDestroyKey(handle) == 0;
        }
    }
}
