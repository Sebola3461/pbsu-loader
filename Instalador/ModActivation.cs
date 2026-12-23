using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PbsuLoader
{
    sealed class OptionalMod
    {
        public string Id, Name, Description, Version;
        public bool Enabled;
        /// <summary>DLLs dele em Mods, pelo nome de quando estão ligadas.</summary>
        public IReadOnlyList<string> Files = new string[0];
        /// <summary>Ids de outros opcionais sem os quais este não funciona.</summary>
        public IReadOnlyList<string> Requires = new string[0];
    }

    /// <summary>
    /// Liga e desliga mods pelo nome do arquivo: o MelonLoader só carrega Mods\*.dll, então "X.dll.disabled" fica de fora.
    /// O próprio arquivo guarda a escolha, que vale também para quem abre o jogo sem o launcher.
    /// </summary>
    static class ModActivation
    {
        internal const string DisabledSuffix = ".disabled";
        const string Dll = ".dll";

        /// <summary>O arquivo como está no disco: com o nome normal ou, só para DLL desligada, com o sufixo.</summary>
        public static string CurrentPath(string file)
            => !File.Exists(file) && file.EndsWith(Dll, StringComparison.OrdinalIgnoreCase) && File.Exists(file + DisabledSuffix) ? file + DisabledSuffix : file;

        /// <summary>Os mods que o jogador pode desligar. Os obrigatórios ficam de fora.</summary>
        public static IReadOnlyList<OptionalMod> List(Catalogo catalog, string game)
        {
            string folder = Path.Combine(game, "Mods");
            if (!Directory.Exists(folder)) return new OptionalMod[0];
            var registry = Registro.Abrir(game);
            var mods = Directory.GetFiles(folder).Select(DllName).Where(name => name != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .GroupBy(name => OwnerOf(name, catalog, registry) ?? name, StringComparer.OrdinalIgnoreCase)
                .Where(group => catalog.Mod(group.Key)?.Obrigatorio != true)
                .Select(group => Describe(group.Key, group.ToList(), folder, catalog, registry))
                .OrderBy(mod => mod.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var mod in mods)
                mod.Requires = mod.Requires.Where(id => mods.Any(m => Same(m.Id, id))).ToList();
            return mods;
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        static string DllName(string path)
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - DisabledSuffix.Length);
            return name.EndsWith(Dll, StringComparison.OrdinalIgnoreCase) ? name : null;
        }

        static string OwnerOf(string dll, Catalogo catalog, Registro registry)
            => catalog.Mods.FirstOrDefault(m => Same(Path.ChangeExtension(m.Origem.Arquivo, Dll), dll))?.Id
                ?? registry.Mods.FirstOrDefault(p => p.Value.Arquivos.ContainsKey("Mods/" + dll)).Key;

        static OptionalMod Describe(string id, IReadOnlyList<string> files, string folder, Catalogo catalog, Registro registry)
        {
            var known = catalog.Mod(id);
            registry.Mods.TryGetValue(id, out var installed);
            return new OptionalMod
            {
                Id = id,
                Name = known?.Nome ?? Path.GetFileNameWithoutExtension(files[0]),
                Description = known?.Descricao ?? "",
                Version = installed?.Versao ?? "",
                Files = files,
                Enabled = files.Any(f => File.Exists(Path.Combine(folder, f))),
                Requires = known?.Dependencias ?? new List<string>(),
            };
        }

        /// <exception cref="IOException">Um arquivo está em uso. Os mods anteriores a ele já mudaram.</exception>
        public static void Apply(string game, IEnumerable<OptionalMod> mods, ICollection<string> enabledIds, Action<string> log)
        {
            foreach (var mod in mods)
            {
                bool enable = enabledIds.Contains(mod.Id);
                foreach (string file in mod.Files) SetEnabled(game, file, enable);
                if (enable != mod.Enabled) log(mod.Name + (enable ? ": ligado." : ": desligado."));
            }
        }

        static void SetEnabled(string game, string file, bool enable)
        {
            string on = Path.Combine(game, "Mods", file), off = on + DisabledSuffix;
            if (enable)
            {
                if (!File.Exists(on) && File.Exists(off)) File.Move(off, on);
                return;
            }
            if (!File.Exists(on)) return;
            if (File.Exists(off)) KeepLeftover(game, off);
            File.Move(on, off);
        }

        // Sobra de uma cópia manual com o mod já desligado: sai do caminho sem ser apagada.
        static void KeepLeftover(string game, string file)
        {
            string kept = Path.Combine(game, Instalacao.ReplacedFilesFolder.Replace('/', '\\'), "Mods", Path.GetFileName(file));
            Directory.CreateDirectory(Path.GetDirectoryName(kept));
            File.Copy(file, kept, true);
            File.Delete(file);
        }
    }

    /// <summary>O que o jogador marcou na lista, sem deixar ligado um mod cujo requisito está desligado.</summary>
    sealed class ModSelection
    {
        public IReadOnlyList<OptionalMod> Mods { get; }
        public HashSet<string> EnabledIds { get; }

        public ModSelection(IReadOnlyList<OptionalMod> mods)
        {
            Mods = mods;
            EnabledIds = new HashSet<string>(mods.Where(m => m.Enabled).Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
        }

        public bool HasChanges => Mods.Any(m => m.Enabled != EnabledIds.Contains(m.Id));

        public void Set(string id, bool enabled)
        {
            if (enabled ? !EnabledIds.Add(id) : !EnabledIds.Remove(id)) return;
            var linked = enabled
                ? Mods.Where(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)).SelectMany(m => m.Requires)
                : Mods.Where(m => m.Requires.Contains(id, StringComparer.OrdinalIgnoreCase)).Select(m => m.Id);
            foreach (string other in linked.ToList()) Set(other, enabled);
        }

        public void SetAll(bool enabled)
        {
            foreach (var mod in Mods) Set(mod.Id, enabled);
        }
    }
}
