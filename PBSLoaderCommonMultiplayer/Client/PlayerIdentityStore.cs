using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MelonLoader;
using Microsoft.Win32;
using PBSLoaderCommonMultiplayer.Protocol.Security;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// A chave que diz quem é o jogador nos servidores dedicados. Fica em %LOCALAPPDATA%, fora da pasta do jogo, porque muita
    /// gente copia a pasta do jogo para um amigo, e protegida pelo Windows (DPAPI), que só abre na conta de quem a criou.
    /// </summary>
    internal static class PlayerIdentityStore
    {
        const string FileName = "identidade-jogador.key";
        const int NeverPromptUser = 1;

        /// <summary>
        /// A identidade gravada, ou uma nova na primeira vez. Sem conseguir ler ou gravar, devolve uma que só vale até fechar o jogo:
        /// o jogador entra, mas um cargo de moderador não o reconhece.
        /// </summary>
        internal static PlayerIdentity LoadOrCreate()
        {
            string? machineId = ReadMachineId();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (local.Length == 0) return Temporary(machineId, "sem pasta de dados do usuário");
            string path = Path.Combine(local, PBSLoaderCommonMultiplayerMod.ModName, FileName);
            try
            {
                if (File.Exists(path) && Read(path, machineId) is { } saved) return saved;
                return CreateAndSave(path, machineId);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or DllNotFoundException)
            {
                return Temporary(machineId, e.Message);
            }
        }

        static PlayerIdentity Temporary(string? machineId, string why)
        {
            MelonLogger.Warning($"[Multiplayer] identidade só para esta sessão: {why}");
            return PlayerIdentity.Create(machineId);
        }

        /// <summary>Null quando o conteúdo não serve mais (outra conta do Windows, arquivo estragado); ele é guardado com outro nome.</summary>
        static PlayerIdentity? Read(string path, string? machineId)
        {
            byte[] stored = File.ReadAllBytes(path);
            byte[]? key = null;
            try
            {
                key = Transform(stored, protect: false);
                return PlayerIdentity.Import(key, machineId);
            }
            catch (Exception e) when (e is Win32Exception or InvalidDataException)
            {
                string aside = $"{path}.invalida-{DateTime.UtcNow:yyyyMMddHHmmss}";
                File.Move(path, aside);
                MelonLogger.Warning($"[Multiplayer] a identidade gravada não abre ({e.Message}); guardada em {Path.GetFileName(aside)}, e uma nova será criada");
                return null;
            }
            finally
            {
                if (key != null) CryptographicOperations.ZeroMemory(key);
            }
        }

        static PlayerIdentity CreateAndSave(string path, string? machineId)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            PlayerIdentity created = PlayerIdentity.Create(machineId);
            byte[] key = created.ExportPrivateKey();
            string partial = $"{path}.{Environment.ProcessId}.novo";
            try
            {
                File.WriteAllBytes(partial, Transform(key, protect: true));
                File.Move(partial, path);
                MelonLogger.Msg($"[Multiplayer] identidade criada: {created.ShortFingerprint}");
                return created;
            }
            catch
            {
                created.Dispose();
                File.Delete(partial);
                throw;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        static string? ReadMachineId()
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? cryptography = root.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                return cryptography?.GetValue("MachineGuid") as string;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return null;
            }
        }

        static byte[] Transform(byte[] data, bool protect)
        {
            var output = default(DataBlob);
            GCHandle pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var input = new DataBlob { Size = data.Length, Data = pinned.AddrOfPinnedObject() };
                bool done = protect
                    ? CryptProtectData(ref input, FileName, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NeverPromptUser, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NeverPromptUser, ref output);
                if (!done) throw new Win32Exception(Marshal.GetLastWin32Error());
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                pinned.Free();
                Release(output);
            }
        }

        static void Release(DataBlob blob)
        {
            if (blob.Data == IntPtr.Zero) return;
            Marshal.Copy(new byte[blob.Size], 0, blob.Data, blob.Size);
            LocalFree(blob.Data);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DataBlob
        {
            public int Size;
            public IntPtr Data;
        }

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CryptProtectData(ref DataBlob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob output);

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob output);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr LocalFree(IntPtr memory);
    }
}
