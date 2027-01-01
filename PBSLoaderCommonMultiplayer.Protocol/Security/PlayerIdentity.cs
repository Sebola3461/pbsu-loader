using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PBSLoaderCommonMultiplayer.Protocol.Wire;

namespace PBSLoaderCommonMultiplayer.Protocol.Security
{
    /// <summary>
    /// Quem é o jogador, conferido com <see cref="PlayerIdentity.Verify"/>. <paramref name="DeviceCode"/> é declarado pelo mod:
    /// serve para reconhecer um banido que trocou de chave, nunca para dar cargo. Zerado quer dizer desconhecido.
    /// </summary>
    public sealed record PlayerProof(byte[] PublicKey, byte[] DeviceCode, byte[] Signature)
    {
        internal void Write(PacketWriter w)
        {
            if (PublicKey.Length != ProtocolLimits.PublicKeyBytes || DeviceCode.Length != ProtocolLimits.DeviceCodeBytes
                || Signature.Length != ProtocolLimits.SignatureBytes) throw new ArgumentException("player proof size");
            w.WriteBytes(PublicKey).WriteBytes(DeviceCode).WriteBytes(Signature);
        }

        internal static PlayerProof Read(ref PacketReader r) => new(
            r.ReadBytes(ProtocolLimits.PublicKeyBytes),
            r.ReadBytes(ProtocolLimits.DeviceCodeBytes),
            r.ReadBytes(ProtocolLimits.SignatureBytes));
    }

    /// <summary>
    /// A chave do jogador, que nunca sai do computador dele. Ele assina o nonce do desafio junto com a chave pública do
    /// servidor, então um servidor não consegue repassar a assinatura para entrar em outro no lugar do jogador (ADR-MP12).
    /// </summary>
    public sealed class PlayerIdentity : IDisposable
    {
        static readonly byte[] ProofDomain = Encoding.ASCII.GetBytes("PBMP-PLAYER-v4");
        static readonly byte[] RequestDomain = Encoding.ASCII.GetBytes("PBMP-REQUEST-v4");
        static readonly byte[] DeviceDomain = Encoding.ASCII.GetBytes("PBMP-DEVICE-v4");

        readonly ServerIdentity _key;
        readonly string? _machineId;

        PlayerIdentity(ServerIdentity key, string? machineId) => (_key, _machineId) = (key, string.IsNullOrWhiteSpace(machineId) ? null : machineId.Trim());

        public string ShortFingerprint => _key.ShortFingerprint;

        /// <param name="machineId">Identificador do sistema operacional, ou null se não deu para ler.</param>
        public static PlayerIdentity Create(string? machineId) => new(ServerIdentity.Create(), machineId);

        /// <summary>Lança <see cref="InvalidDataException"/> para chave que não seja ECDSA P-256.</summary>
        public static PlayerIdentity Import(ReadOnlySpan<byte> privateKey, string? machineId) => new(ServerIdentity.Import(privateKey), machineId);

        public byte[] ExportPrivateKey() => _key.ExportPrivateKey();

        public PlayerProof Prove(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> serverPublicKey)
        {
            byte[] device = DeviceCodeFor(serverPublicKey);
            return new PlayerProof(_key.PublicKey, device, _key.SignRaw(ProofPayload(nonce, serverPublicKey, device)));
        }

        public static bool Verify(PlayerProof proof, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> serverPublicKey) =>
            ServerIdentity.VerifyRaw(proof.PublicKey, ProofPayload(nonce, serverPublicKey, proof.DeviceCode), proof.Signature);

        /// <summary>Assina um pedido desta sessão; o nonce do desafio impede usá-lo em outra.</summary>
        public byte[] SignRequest(ReadOnlySpan<byte> body, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> serverPublicKey) =>
            _key.SignRaw(RequestPayload(body, nonce, serverPublicKey));

        public static bool VerifyRequest(byte[] playerPublicKey, ReadOnlySpan<byte> body, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> nonce,
            ReadOnlySpan<byte> serverPublicKey) =>
            ServerIdentity.VerifyRaw(playerPublicKey, RequestPayload(body, nonce, serverPublicKey), signature.ToArray());

        static byte[] RequestPayload(ReadOnlySpan<byte> body, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> serverPublicKey) =>
            Concat(RequestDomain, nonce.ToArray(), serverPublicKey.ToArray(), body.ToArray());

        /// <summary>Cada servidor vê um código diferente para o mesmo computador, sem como cruzar um com o outro.</summary>
        byte[] DeviceCodeFor(ReadOnlySpan<byte> serverPublicKey)
        {
            string? machineId = LinuxMachineId() ?? _machineId;
            if (machineId == null) return new byte[ProtocolLimits.DeviceCodeBytes];
            return SHA256.HashData(Concat(DeviceDomain, serverPublicKey.ToArray(), Encoding.UTF8.GetBytes(machineId)));
        }

        /// <summary>
        /// O identificador do Linux quando o jogo roda no Wine/Proton. Lá o MachineGuid que o mod lê pertence ao prefixo, e
        /// apagar o prefixo gera outro; o do Linux só muda reinstalando o sistema, como o MachineGuid no Windows.
        /// No Windows o caminho não existe, e o resultado é null.
        /// </summary>
        static string? LinuxMachineId()
        {
            if (!OperatingSystem.IsWindows()) return null;
            // "\\?\unix" é o acesso do Wine aos arquivos do Linux, que funciona mesmo sem a unidade Z: no prefixo
            foreach (string path in new[] { @"\\?\unix\etc\machine-id", @"\\?\unix\var\lib\dbus\machine-id" })
            {
                try
                {
                    string id = File.ReadAllText(path).Trim();
                    if (id.Length == 32 && id.All(Uri.IsHexDigit)) return "linux:" + id;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    // não é Wine, ou o arquivo não está acessível: fica o identificador que o mod passou
                }
            }
            return null;
        }

        static byte[] ProofPayload(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> serverPublicKey, byte[] deviceCode)
        {
            var version = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(version, ProtocolLimits.Version);
            return Concat(ProofDomain, version, nonce.ToArray(), serverPublicKey.ToArray(), deviceCode);
        }

        static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

        public void Dispose() => _key.Dispose();
    }
}
