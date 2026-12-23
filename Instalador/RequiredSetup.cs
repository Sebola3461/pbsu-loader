using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PbsuLoader
{
    /// <summary>O que falta numa pasta do jogo para ele abrir com o MelonLoader e os mods obrigatórios em dia.</summary>
    sealed class SetupStatus
    {
        public string Folder;
        /// <summary>Null quando o catálogo não conhece esta versão do jogo.</summary>
        public string GameVersion;
        public bool NeedsMelon, MelonInstalled;
        /// <summary>O MelonLoader ainda vai gerar os arquivos dele: a próxima abertura do jogo demora minutos.</summary>
        public bool FirstLaunchPending;
        public bool ReplacesFilesChangedByHand;
        public IReadOnlyList<EstadoMod> Pending = new EstadoMod[0];
        /// <summary>Obrigatórios ausentes que não dá para baixar agora (sem rede ou sem release).</summary>
        public IReadOnlyList<string> Unavailable = new string[0];
        public Registro Registry;

        public bool IsComplete => !NeedsMelon && Pending.Count == 0 && Unavailable.Count == 0;
        public int StepCount => Pending.Count + (NeedsMelon ? 1 : 0);
    }

    sealed class RequiredModsUnavailableException : Exception
    {
        public RequiredModsUnavailableException(IEnumerable<string> names)
            : base("não consegui obter: " + string.Join(", ", names)) { }
    }

    /// <summary>Confere e instala só o MelonLoader e os mods obrigatórios; os da comunidade ficam com o modo avançado.</summary>
    sealed class RequiredSetup
    {
        internal delegate EstadoMod Evaluator(ModDoCatalogo mod, string folder, Registro registry, string localBuild);

        readonly Catalogo _catalog;
        readonly Action<string> _log;

        internal Evaluator Evaluate = (mod, folder, registry, localBuild) => Instalacao.Avaliar(mod, folder, registry, false, localBuild);
        internal Action<EstadoMod, string, Registro, Action<string>> InstallMod = Instalacao.Instalar;
        internal Action<Catalogo, string, Action<string>> InstallMelon = Instalacao.InstalarMelon;
        internal Func<Dictionary<string, string>> LocalBuilds = () => Local.Ativo ? Local.Builds(Local.Pastas) : new Dictionary<string, string>();

        public RequiredSetup(Catalogo catalog, Action<string> log)
        {
            _catalog = catalog;
            _log = log;
        }

        public SetupStatus Check(string folder)
        {
            var registry = Registro.Abrir(folder);
            registry.AvisarIgnorados(_log);
            var builds = LocalBuilds();
            var required = _catalog.Mods.Where(m => m.Obrigatorio).Select(m =>
            {
                builds.TryGetValue(Path.GetFileNameWithoutExtension(m.Origem.Arquivo), out var localBuild);
                var state = Evaluate(m, folder, registry, localBuild);
                _log(m.Id + ": " + state.Situacao + (state.Detalhe.Length > 0 ? " (" + state.Detalhe + ")" : ""));
                return state;
            }).ToList();
            string melon = Jogo.VersaoMelon(folder);
            var pending = required.Where(e => e.PrecisaInstalar).ToList();
            return new SetupStatus
            {
                Folder = folder,
                GameVersion = Jogo.Versao(folder, _catalog, out _),
                MelonInstalled = melon != null,
                NeedsMelon = melon != _catalog.MelonVersao,
                FirstLaunchPending = !Directory.Exists(Path.Combine(folder, "MelonLoader", "Il2CppAssemblies")),
                Pending = pending,
                Unavailable = required.Where(e => !e.PrecisaInstalar && (!e.Presente || Instalacao.HasMissingFiles(e, folder))).Select(e => e.Mod.Nome).ToList(),
                ReplacesFilesChangedByHand = pending.Any(e => e.Local == null && Instalacao.WasChangedByHand(e, folder)),
                Registry = registry,
            };
        }

        /// <param name="onStep">Recebe quantos passos terminaram e o total.</param>
        /// <exception cref="RequiredModsUnavailableException">Falta um obrigatório que não dá para baixar. O resto foi instalado.</exception>
        public void Apply(SetupStatus status, Action<int, int> onStep)
        {
            int done = 0;
            onStep(done, status.StepCount);
            if (status.NeedsMelon)
            {
                InstallMelon(_catalog, status.Folder, _log);
                onStep(++done, status.StepCount);
            }
            foreach (var mod in status.Pending)
            {
                InstallMod(mod, status.Folder, status.Registry, _log);
                onStep(++done, status.StepCount);
            }
            status.Registry.Salvar();
            Instalacao.GravarConfiaveis(_catalog, status.Folder, _log);
            if (status.Unavailable.Count > 0) throw new RequiredModsUnavailableException(status.Unavailable);
        }
    }
}
