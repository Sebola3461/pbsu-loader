using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Extra.Runtime
{
    /// <summary>
    /// Bundle extra_shaders (contrato-materiais). O IL2CPP do jogo tirou do C# os métodos da AssetBundle, então a carga
    /// chama as funções internas do motor (icalls) direto. Ordem de busca: no modo desenvolvedor,
    /// UserData/PBSLoaderExtra/extra_shaders; senão, o recurso embutido no DLL.
    /// </summary>
    internal static class ShaderBundle
    {
        internal const string FileName = "extra_shaders";
        const string Resource = "Extra.extra_shaders";

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr LoadFromMemoryFn(IntPtr bytes, uint crc);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr LoadWithSubAssetsFn(IntPtr bundle, IntPtr name, IntPtr type);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void UnloadFn(IntPtr bundle, bool unloadAllObjects);

        static LoadFromMemoryFn _loadFromMemory;
        static LoadWithSubAssetsFn _loadWithSubAssets;
        static UnloadFn _unload;

        static IntPtr _bundle;
        static IntPtr _bundleHandle;
        static readonly Dictionary<string, Shader> _shaders = new(StringComparer.Ordinal);
        static readonly List<IntPtr> _shaderHandles = new();

        internal static string Source { get; private set; } = "";
        internal static bool Loaded => _bundle != IntPtr.Zero;
        internal static string LastError { get; private set; } = "";
        internal static IReadOnlyDictionary<string, Shader> Shaders => _shaders;

        /// <summary>Shader do bundle pelo nome do contrato (Extra/Standard...), ou null.</summary>
        internal static Shader Find(string name)
        {
            if (!_shaders.TryGetValue(name, out var s)) return null;
            if (s == null || s.WasCollected) { _shaders.Remove(name); return null; }
            return s;
        }

        static string DevPath => Path.Combine(ExtraMod.UserData, FileName);

        static T Icall<T>(string name) where T : Delegate
        {
            var p = IL2CPP.il2cpp_resolve_icall(name);
            if (p == IntPtr.Zero) throw new MissingMethodException("icall ausente no jogo: " + name);
            return Marshal.GetDelegateForFunctionPointer<T>(p);
        }

        /// <summary>Carrega (ou recarrega) o bundle. Falha vira log e false: sem bundle, o Extra fica nos materiais do Piglet.</summary>
        internal static bool Load()
        {
            Unload();
            byte[] bytes = null;
            try
            {
                if (ExtraMod.DevMode.Value && File.Exists(DevPath)) { bytes = File.ReadAllBytes(DevPath); Source = DevPath; }
                else
                {
                    using var s = typeof(ShaderBundle).Assembly.GetManifestResourceStream(Resource);
                    if (s != null)
                    {
                        using var ms = new MemoryStream();
                        s.CopyTo(ms);
                        bytes = ms.ToArray();
                        Source = "embutido";
                    }
                }
                if (bytes == null) { LastError = "bundle extra_shaders ausente (nem em UserData no modo desenvolvedor, nem embutido)"; ExtraMod.Log.Warning(LastError); return false; }

                _loadFromMemory ??= Icall<LoadFromMemoryFn>("UnityEngine.AssetBundle::LoadFromMemory_Internal");
                _loadWithSubAssets ??= Icall<LoadWithSubAssetsFn>("UnityEngine.AssetBundle::LoadAssetWithSubAssets_Internal");
                _unload ??= Icall<UnloadFn>("UnityEngine.AssetBundle::Unload");

                var data = new Il2CppStructArray<byte>(bytes);
                _bundle = _loadFromMemory(data.Pointer, 0);
                // O array do IL2CPP não pode ser coletado enquanto o motor lê dele.
                GC.KeepAlive(data);
                if (_bundle == IntPtr.Zero) { LastError = $"o jogo recusou o bundle ({Source})"; ExtraMod.Log.Warning(LastError); return false; }
                // Sem a âncora no GC do IL2CPP, o bundle pode ser coletado enquanto os shaders dele estão em uso.
                _bundleHandle = IL2CPP.il2cpp_gchandle_new(_bundle, false);

                // Nome vazio = todos os assets do tipo (é o que AssetBundle.LoadAllAssets faz por dentro).
                var all = _loadWithSubAssets(_bundle, IL2CPP.ManagedStringToIl2Cpp(""), Il2CppType.Of<Shader>().Pointer);
                if (all != IntPtr.Zero)
                    foreach (var o in new Il2CppReferenceArray<Object>(all))
                    {
                        var sh = o?.TryCast<Shader>();
                        if (sh == null) continue;
                        _shaders[sh.name] = sh;
                        _shaderHandles.Add(IL2CPP.il2cpp_gchandle_new(sh.Pointer, false));
                        sh.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                        ExtraMod.Log.Msg($"shader {sh.name}: suportado {sh.isSupported}");
                    }
                LastError = _shaders.Count == 0 ? "o bundle não tem shaders" : "";
                ExtraMod.Log.Msg($"bundle extra_shaders ({Source}, {bytes.Length / 1024} KB): {_shaders.Count} shader(s)");
                return _shaders.Count > 0;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                ExtraMod.Log.Warning("bundle extra_shaders: " + e);
                Unload();
                return false;
            }
        }

        static void Unload()
        {
            foreach (var h in _shaderHandles) IL2CPP.il2cpp_gchandle_free(h);
            _shaderHandles.Clear();
            _shaders.Clear();
            if (_bundle == IntPtr.Zero) return;
            // false: os shaders já entregues aos materiais continuam valendo até os materiais serem refeitos.
            try { _unload?.Invoke(_bundle, false); } catch (Exception e) { ExtraMod.Log.Warning("descarregar bundle: " + e.Message); }
            IL2CPP.il2cpp_gchandle_free(_bundleHandle);
            _bundle = IntPtr.Zero;
        }

        internal static string Describe() =>
            Loaded ? $"bundle {Source}: " + string.Join(", ", _shaders.Values.Select(s => $"{s.name} ({(s.isSupported ? "ok" : "não suportado")})"))
                   : "bundle não carregado" + (LastError.Length > 0 ? ": " + LastError : "");
    }
}
