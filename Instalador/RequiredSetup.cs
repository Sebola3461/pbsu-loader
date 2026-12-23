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
        /// <summary>O MelonLoader vai precisar do .NET e ele ainda não está na pasta dele.</summary>
        public bool NeedsRuntime;
        /// <summary>O MelonLoader ainda vai gerar os arquivos dele: a próxima abertura do jogo demora minutos.</summary>
        public bool FirstLaunchPending;
        public IReadOnlyList<EstadoMod> Pending = new EstadoMod[0];
        /// <summary>Têm versão nova, mas ficam como estão: foram trocados à mão, o jogador voltou de versão ou dependem de um desses.</summary>
        public IReadOnlyList<EstadoMod> Held = new EstadoMod[0];
        /// <summary>O jogador voltou de versão do MelonLoader e o catálogo ainda aponta para a que ele recusou.</summary>
        public bool HoldsMelon;
        /// <summary>Obrigatórios ausentes que não dá para baixar agora (sem rede ou sem release).</summary>
        public IReadOnlyList<string> Unavailable = new string[0];
        /// <summary>Um obrigatório já instalado perdeu arquivos, por exemplo para o antivírus.</summary>
        public bool IsDamaged;
        /// <summary>Algum obrigatório já está no jogo: ele já é um jogo com o PBSLoader.</summary>
        public bool HasLoader;
        /// <summary>O jogador pediu para trocar também o que estava ficando como está.</summary>
        public bool IncludesHeld;
        public bool CanRollBack, HasShortcut;
        public Registro Registry;

        public bool IsComplete => !NeedsMelon && Pending.Count == 0 && Unavailable.Count == 0;
        /// <summary>O jogo já abre com o que tem; falta, no máximo, trocar versões.</summary>
        public bool IsPlayable => MelonInstalled && !IsDamaged && Unavailable.Count == 0 && Pending.All(e => e.Presente);
        /// <summary>Dá para pôr em dia sem perguntar: o jogador já escolheu usar o PBSLoader neste jogo.</summary>
        public bool CanUpdateByItself => !IsComplete && MelonInstalled && HasLoader && Unavailable.Count == 0;
        public bool HoldsUpdates => HoldsMelon || Held.Count > 0;
        public int StepCount => Pending.Count + (NeedsMelon ? 1 : 0) + (NeedsRuntime ? 1 : 0);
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
        internal Func<EstadoMod, Action<string>, string> DownloadMod = Instalacao.Download;
        internal Action<EstadoMod, string, string, Registro, Action<string>> InstallMod = Instalacao.InstallFile;
        internal Func<Catalogo, Action<string>, string> DownloadMelon = Instalacao.DownloadMelon, DownloadRuntime = Instalacao.DownloadRuntime;
        internal Func<Dictionary<string, string>> LocalBuilds = () => Local.Ativo ? Local.Builds(Local.Pastas) : new Dictionary<string, string>();

        public RequiredSetup(Catalogo catalog, Action<string> log)
        {
            _catalog = catalog;
            _log = log;
        }

        /// <param name="includeHeld">O jogador pediu para atualizar também o que estava ficando como está.</param>
        public SetupStatus Check(string folder, bool includeHeld = false)
        {
            var registry = Registro.Abrir(folder);
            registry.AvisarIgnorados(_log);
            var required = EvaluateRequired(folder, registry);
            var refused = includeHeld ? new Dictionary<string, object>() : UpdateBackup.Refused(folder);
            var outdated = required.Where(e => e.PrecisaInstalar).ToList();
            var held = includeHeld ? new List<EstadoMod>() : FindHeld(outdated, folder, refused);
            string melon = Jogo.VersaoMelon(folder);
            // Sem rede vale o catálogo de dentro do .exe, que pode pedir um MelonLoader mais antigo que o instalado.
            bool melonOutdated = melon != _catalog.MelonVersao && (melon == null || !_catalog.IsEmbedded);
            bool holdsMelon = melon != null && melonOutdated && IsRefused(refused, UpdateBackup.MelonId, _catalog.MelonSha256);
            bool firstLaunch = !Directory.Exists(Path.Combine(folder, "MelonLoader", "Il2CppAssemblies"));
            bool needsMelon = melonOutdated && !holdsMelon;
            bool losesRuntime = needsMelon && melon != null;
            return new SetupStatus
            {
                Folder = folder,
                GameVersion = Jogo.Versao(folder, _catalog, out _),
                MelonInstalled = melon != null,
                NeedsMelon = needsMelon,
                HoldsMelon = holdsMelon,
                NeedsRuntime = _catalog.RuntimeUrl != null && (losesRuntime || (needsMelon || firstLaunch) && !Instalacao.HasRuntime(folder)),
                FirstLaunchPending = firstLaunch,
                Pending = outdated.Except(held).ToList(),
                Held = held,
                IsDamaged = required.Any(e => Instalacao.HasMissingFiles(e, folder)),
                HasLoader = required.Any(e => e.Presente),
                IncludesHeld = includeHeld,
                Unavailable = required.Where(e => !e.PrecisaInstalar && (!e.Presente || Instalacao.HasMissingFiles(e, folder))).Select(e => e.Mod.Nome).ToList(),
                CanRollBack = UpdateBackup.CanRollBack(folder),
                Registry = registry,
            };
        }

        List<EstadoMod> EvaluateRequired(string folder, Registro registry)
        {
            var builds = LocalBuilds();
            return _catalog.Mods.Where(m => m.Obrigatorio).Select(m =>
            {
                builds.TryGetValue(Path.GetFileNameWithoutExtension(m.Origem.Arquivo), out var localBuild);
                var state = Evaluate(m, folder, registry, localBuild);
                _log(m.Id + ": " + state.Situacao + (state.Detalhe.Length > 0 ? " (" + state.Detalhe + ")" : ""));
                return state;
            }).ToList();
        }

        static bool IsRefused(Dictionary<string, object> refused, string id, string sha256)
            => sha256 != null && refused.TryGetValue(id, out var value) && string.Equals(value as string, sha256, StringComparison.OrdinalIgnoreCase);

        static List<EstadoMod> FindHeld(List<EstadoMod> outdated, string folder, Dictionary<string, object> refused)
        {
            var replaceable = outdated.Where(e => e.Local == null && !Instalacao.HasMissingFiles(e, folder)).ToList();
            var held = replaceable.Where(e => IsRefused(refused, e.Mod.Id, e.Remoto?.Sha256) || Instalacao.WasChangedByHand(e, folder)).ToList();
            // Um mod novo em cima de uma base antiga pode não abrir: quem depende de um parado espera com ele.
            List<EstadoMod> dependents;
            do
            {
                dependents = replaceable.Except(held).Where(e => e.Presente && e.Mod.Dependencias.Any(d => held.Any(h => h.Mod.Id == d))).ToList();
                held.AddRange(dependents);
            } while (dependents.Count > 0);
            return held;
        }

        /// <summary>Baixa tudo e só então mexe no jogo. Uma falha no meio da troca devolve os arquivos que estavam lá.</summary>
        /// <param name="onStep">Recebe quantos arquivos já baixaram e o total.</param>
        /// <exception cref="RequiredModsUnavailableException">Falta um obrigatório que não dá para baixar. O resto foi instalado.</exception>
        public void Apply(SetupStatus status, Action<int, int> onStep)
        {
            var mods = new List<KeyValuePair<EstadoMod, string>>();
            string melon = null, runtime = null;
            try
            {
                int done = 0;
                onStep(done, status.StepCount);
                if (status.NeedsMelon)
                {
                    melon = DownloadMelon(_catalog, _log);
                    onStep(++done, status.StepCount);
                }
                if (status.NeedsRuntime)
                {
                    runtime = TryDownloadRuntime();
                    onStep(++done, status.StepCount);
                }
                foreach (var mod in status.Pending)
                {
                    mods.Add(new KeyValuePair<EstadoMod, string>(mod, DownloadMod(mod, _log)));
                    onStep(++done, status.StepCount);
                }
                if (status.StepCount > 0) Swap(status, mods, melon, runtime);
            }
            finally
            {
                foreach (var mod in mods) Instalacao.DeleteDownload(mod.Key, mod.Value);
                if (melon != null) Instalacao.ApagarSeExistir(melon);
                if (runtime != null) Instalacao.ApagarSeExistir(runtime);
            }
            if (status.IncludesHeld) UpdateBackup.ForgetRefused(status.Folder);
            status.Registry.Salvar();
            Instalacao.GravarConfiaveis(_catalog, status.Folder, _log);
            if (status.Unavailable.Count > 0) throw new RequiredModsUnavailableException(status.Unavailable);
        }

        // O MelonLoader sabe buscar o .NET sozinho: a falta dele atrasa a primeira abertura, mas não impede de jogar.
        string TryDownloadRuntime()
        {
            try { return DownloadRuntime(_catalog, _log); }
            catch (Exception e)
            {
                _log("  Não consegui baixar o .NET: " + e.Message + " O MelonLoader vai buscar na primeira abertura.");
                return null;
            }
        }

        void TryInstallRuntime(string zip, string folder)
        {
            try { Instalacao.InstallRuntimeFile(zip, folder, _log); }
            catch (Exception e) { _log("  Não consegui instalar o .NET: " + e.Message + " O MelonLoader vai buscar na primeira abertura."); }
        }

        void Swap(SetupStatus status, List<KeyValuePair<EstadoMod, string>> mods, string melon, string runtime)
        {
            var files = mods.SelectMany(m => Instalacao.FilesTouchedBy(m.Key, m.Value, status.Folder)).ToList();
            var incoming = status.Pending.Where(e => e.Remoto?.Sha256 != null).ToDictionary(e => e.Mod.Id, e => e.Remoto.Sha256);
            bool replacesMelon = status.NeedsMelon && status.MelonInstalled;
            if (replacesMelon) incoming[UpdateBackup.MelonId] = _catalog.MelonSha256;
            bool isUpdate = replacesMelon || status.Pending.Any(e => e.Presente);
            var backup = UpdateBackup.Create(status.Folder, files, incoming, isUpdate, replacesMelon);
            try
            {
                if (melon != null) Instalacao.InstallMelonFile(_catalog, melon, status.Folder, _log);
                if (runtime != null) TryInstallRuntime(runtime, status.Folder);
                foreach (var mod in mods) InstallMod(mod.Key, mod.Value, status.Folder, status.Registry, _log);
                status.Registry.Salvar();
                backup.Complete();
            }
            catch (Exception e)
            {
                _log("A troca de arquivos falhou (" + e.Message + "). Voltando ao que era antes.");
                backup.Restore();
                throw;
            }
        }
    }
}
