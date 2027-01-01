using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PBSLoaderCommonMultiplayer.Protocol.Content;

namespace PBSLoaderCommonMultiplayer.Protocol.Security
{
    /// <summary>
    /// Identidade criptográfica do servidor (ECDSA NIST P-256 nativo do .NET). Assina <c>InfoResponse</c> e
    /// <c>Challenge</c> (incluindo o hash do catálogo) para que o cliente detecte servidor falso ou adulteração de catálogo
    /// mesmo sem TLS no HTTP. Chave pública (64 B, X||Y) e assinatura (64 B, IEEE P1363) têm tamanho fixo, sem ASN.1 na rede.
    /// </summary>
    public sealed class ServerIdentity : IDisposable
    {
        public const int PublicKeyBytes = ProtocolLimits.PublicKeyBytes;
        public const int SignatureBytes = ProtocolLimits.SignatureBytes;
        const int CoordinateBytes = 32;
        const int MaxKeyFileBytes = 4096;

        static readonly byte[] InfoDomain = Encoding.ASCII.GetBytes("PBMP-INFO-v3");
        static readonly byte[] ChallengeDomain = Encoding.ASCII.GetBytes("PBMP-CHALLENGE-v3");

        readonly P256Key _key;
        readonly byte[] _publicKey;
        readonly object _signGate = new();
        bool _disposed;

        ServerIdentity(P256Key key, byte[] publicKey)
        {
            _key = key;
            _publicKey = publicKey;
            Fingerprint = FingerprintOf(publicKey);
            ShortFingerprint = ShortFingerprintOf(Fingerprint);
        }

        /// <summary>Chave pública de 64 bytes (X || Y em big-endian).</summary>
        public byte[] PublicKey => (byte[])_publicKey.Clone();

        /// <summary>SHA-256 em hex minúsculo da chave pública (64 caracteres).</summary>
        public string Fingerprint { get; }

        /// <summary>Versão curta para mostrar na tela e no log (16 hex em blocos de 4).</summary>
        public string ShortFingerprint { get; }

        /// <summary>Gera uma identidade nova em memória.</summary>
        public static ServerIdentity Create()
        {
            P256Key key = P256Key.Generate();
            return new ServerIdentity(key, key.ExportPublicKey());
        }

        /// <summary>
        /// Lê a chave privada PKCS#8 de <paramref name="path"/> ou gera e grava uma nova na primeira execução. Nunca
        /// sobrescreve um arquivo existente corrompido (isso trocaria a identidade do servidor sem aviso) e recusa links.
        /// </summary>
        public static ServerIdentity LoadOrCreate(string path)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full) ?? ".";
            if (Directory.Exists(dir) && ContentPaths.PassesThroughLink(Path.GetPathRoot(full) ?? dir, dir))
                throw new InvalidDataException("pasta da chave passa por link ou junção");

            if (File.Exists(full))
            {
                var info = new FileInfo(full);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("arquivo de identidade é um link");
                if (info.Length <= 0 || info.Length > MaxKeyFileBytes)
                    throw new InvalidDataException("arquivo de identidade com tamanho inválido");
                return Import(File.ReadAllBytes(full));
            }

            Directory.CreateDirectory(dir);
            if (ContentPaths.PassesThroughLink(Path.GetPathRoot(full) ?? dir, dir))
                throw new InvalidDataException("pasta da chave passa por link ou junção");
            ServerIdentity created = Create();
            string temp = full + ContentPaths.TemporarySuffix;
            try
            {
                File.WriteAllBytes(temp, created.ExportPrivateKey());
                File.Move(temp, full, overwrite: false);
                return created;
            }
            catch
            {
                created.Dispose();
                if (File.Exists(temp)) File.Delete(temp);
                throw;
            }
        }

        /// <summary>Lê uma chave privada PKCS#8; <see cref="InvalidDataException"/> se não for ECDSA P-256.</summary>
        internal static ServerIdentity Import(ReadOnlySpan<byte> privateKey)
        {
            P256Key? key = null;
            try
            {
                key = P256Key.ImportPkcs8(privateKey);
                return new ServerIdentity(key, key.ExportPublicKey());
            }
            catch (CryptographicException e)
            {
                key?.Dispose();
                throw new InvalidDataException("chave de identidade corrompida: " + e.Message, e);
            }
            catch
            {
                key?.Dispose();
                throw;
            }
        }

        internal byte[] ExportPrivateKey() => _key.ExportPkcs8();

        public byte[] SignInfo(uint token, ushort protocolVersion, byte[]? catalogSha256) =>
            Sign(BuildInfoPayload(token, protocolVersion, catalogSha256));

        public static bool VerifyInfo(ReadOnlySpan<byte> publicKey, uint token, ushort protocolVersion, byte[]? catalogSha256,
            ReadOnlySpan<byte> signature) =>
            Verify(publicKey, BuildInfoPayload(token, protocolVersion, catalogSha256), signature);

        public byte[] SignChallenge(ushort protocolVersion, ReadOnlySpan<byte> nonce, byte[]? catalogSha256)
        {
            if (nonce.Length != ProtocolLimits.NonceBytes) throw new ArgumentException("nonce size", nameof(nonce));
            return Sign(BuildChallengePayload(protocolVersion, nonce, catalogSha256));
        }

        public static bool VerifyChallenge(ReadOnlySpan<byte> publicKey, ushort protocolVersion, ReadOnlySpan<byte> nonce,
            byte[]? catalogSha256, ReadOnlySpan<byte> signature)
        {
            if (nonce.Length != ProtocolLimits.NonceBytes) return false;
            return Verify(publicKey, BuildChallengePayload(protocolVersion, nonce, catalogSha256), signature);
        }

        internal byte[] SignRaw(byte[] payload) => Sign(payload);

        internal static bool VerifyRaw(ReadOnlySpan<byte> publicKey, byte[] payload, ReadOnlySpan<byte> signature) =>
            Verify(publicKey, payload, signature);

        public static string FingerprintOf(ReadOnlySpan<byte> publicKey)
        {
            if (publicKey.Length != PublicKeyBytes) throw new ArgumentException("public key size", nameof(publicKey));
            return Convert.ToHexString(SHA256.HashData(publicKey)).ToLowerInvariant();
        }

        public static string ShortFingerprintOf(string fingerprint)
        {
            if (string.IsNullOrEmpty(fingerprint) || fingerprint.Length < 16) return fingerprint ?? "";
            return $"{fingerprint.Substring(0, 4)}-{fingerprint.Substring(4, 4)}-{fingerprint.Substring(8, 4)}-{fingerprint.Substring(12, 4)}";
        }

        byte[] Sign(byte[] payload)
        {
            lock (_signGate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(ServerIdentity));
                return _key.SignData(payload);
            }
        }

        static bool Verify(ReadOnlySpan<byte> publicKey, byte[] payload, ReadOnlySpan<byte> signature)
        {
            if (publicKey.Length != PublicKeyBytes || signature.Length != SignatureBytes) return false;
            try
            {
                return P256Key.VerifyData(publicKey, payload, signature);
            }
            catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException or ArgumentException)
            {
                return false;
            }
        }

        static byte[] BuildInfoPayload(uint token, ushort protocolVersion, byte[]? catalogSha256)
        {
            if (catalogSha256 != null && catalogSha256.Length != ProtocolLimits.CatalogDigestBytes)
                throw new ArgumentException("catalog digest", nameof(catalogSha256));
            var payload = new byte[InfoDomain.Length + 2 + 4 + 1 + ProtocolLimits.CatalogDigestBytes];
            int at = 0;
            InfoDomain.CopyTo(payload, at); at += InfoDomain.Length;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(at), protocolVersion); at += 2;
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(at), token); at += 4;
            payload[at++] = catalogSha256 == null ? (byte)0 : (byte)1;
            if (catalogSha256 != null) catalogSha256.CopyTo(payload, at);
            return payload;
        }

        static byte[] BuildChallengePayload(ushort protocolVersion, ReadOnlySpan<byte> nonce, byte[]? catalogSha256)
        {
            if (catalogSha256 != null && catalogSha256.Length != ProtocolLimits.CatalogDigestBytes)
                throw new ArgumentException("catalog digest", nameof(catalogSha256));
            var payload = new byte[ChallengeDomain.Length + 2 + ProtocolLimits.NonceBytes + 1 + ProtocolLimits.CatalogDigestBytes];
            int at = 0;
            ChallengeDomain.CopyTo(payload, at); at += ChallengeDomain.Length;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(at), protocolVersion); at += 2;
            nonce.CopyTo(payload.AsSpan(at)); at += ProtocolLimits.NonceBytes;
            payload[at++] = catalogSha256 == null ? (byte)0 : (byte)1;
            if (catalogSha256 != null) catalogSha256.CopyTo(payload, at);
            return payload;
        }

        public void Dispose()
        {
            lock (_signGate)
            {
                if (_disposed) return;
                _disposed = true;
                _key.Dispose();
            }
        }
    }
}
