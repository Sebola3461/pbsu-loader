using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace PbsuLoader.Testes
{
    [Collection("PastaDeConfianca")]
    public sealed class RequiredSetupTests : IDisposable
    {
        readonly PastaDeTeste _folder = new PastaDeTeste();
        readonly List<string> _calls = new List<string>(), _log = new List<string>();
        readonly Dictionary<string, Situacao> _situations = new Dictionary<string, Situacao>();
        readonly string _trustFolder = Instalacao.PastaDeConfianca;
        readonly Func<string, int, string> _readReleases = Rede.ReadReleases;
        readonly Catalogo _catalog = new Catalogo { MelonVersao = "0.7.3" };

        public RequiredSetupTests()
        {
            Instalacao.PastaDeConfianca = Path.Combine(_folder.Raiz, "confianca");
            _folder.NoJogo("GameAssembly.dll");
            Rede.EsquecerReleases();
            Rede.ReadReleases = (repo, page) => "[]";
        }

        public void Dispose()
        {
            Instalacao.PastaDeConfianca = _trustFolder;
            Rede.ReadReleases = _readReleases;
            Rede.EsquecerReleases();
            _folder.Dispose();
        }

        void Add(string id, Situacao situation, bool required = true)
        {
            _catalog.Mods.Add(new ModDoCatalogo { Id = id, Nome = id, Obrigatorio = required, Origem = new Origem { Repo = "a/b", Arquivo = id + ".dll" } });
            _situations[id] = situation;
        }

        RequiredSetup Setup() => new RequiredSetup(_catalog, _log.Add)
        {
            LocalBuilds = () => new Dictionary<string, string>(),
            Evaluate = (mod, folder, registry, build) => new EstadoMod
            {
                Mod = mod, Situacao = _situations[mod.Id], Detalhe = "detalhe",
                Instalado = _situations[mod.Id] == Situacao.Atualizado ? new Registro.Item() : null,
                Remoto = _situations[mod.Id] == Situacao.Erro ? null : new Lancamento { Versao = "1.0" },
            },
            DownloadMelon = (catalog, log) => { _calls.Add("melon"); return _folder.Zip("version.dll"); },
            DownloadRuntime = (catalog, log) => { _calls.Add("dotnet"); return _folder.Zip("dotnet/dotnet.exe"); },
            DownloadMod = (mod, log) => { _calls.Add(mod.Mod.Id); return _folder.Temporary(mod.Mod.Id + " novo"); },
        };

        [Fact]
        public void InstalaMelonEObrigatorios_SemTocarNosOutros()
        {
            Add("Utils", Situacao.NaoInstalado);
            Add("Interface", Situacao.Atualizado);
            Add("DaComunidade", Situacao.Atualizacao, required: false);
            var setup = Setup();
            var status = setup.Check(_folder.Jogo);
            Assert.False(status.IsComplete);
            Assert.True(status.FirstLaunchPending);
            Assert.Null(status.GameVersion);

            var steps = new List<string>();
            setup.Apply(status, (done, total) => steps.Add(done + "/" + total));
            Assert.Equal(new[] { "melon", "Utils" }, _calls);
            Assert.Equal(new[] { "0/2", "1/2", "2/2" }, steps);
        }

        [Fact]
        public void ObrigatorioSemDownload_InstalaORestoEAvisa()
        {
            Add("Utils", Situacao.NaoInstalado);
            Add("Extra", Situacao.Erro);
            var setup = Setup();
            var status = setup.Check(_folder.Jogo);
            Assert.Equal(new[] { "Extra" }, status.Unavailable);
            var e = Assert.Throws<RequiredModsUnavailableException>(() => setup.Apply(status, (done, total) => { }));
            Assert.Contains("Extra", e.Message);
            Assert.Contains("Utils", _calls);
        }

        [Fact]
        public void ArquivoApagadoESemRede_NaoContaComoPronto()
        {
            Add("Utils", Situacao.Erro);
            var setup = Setup();
            var item = new Registro.Item();
            item.Arquivos["Mods/Utils.dll"] = "abc";
            setup.Evaluate = (mod, folder, registry, build) => new EstadoMod { Mod = mod, Situacao = Situacao.Diferente, Instalado = item };
            Assert.Equal(new[] { "Utils" }, setup.Check(_folder.Jogo).Unavailable);
        }

        string InGame(string relative) => Path.Combine(_folder.Jogo, relative);

        void InstallMelon()
        {
            // Sem versão no arquivo, o MelonLoader instalado conta como "?".
            _folder.NoJogo("MelonLoader/net6/MelonLoader.dll");
            _folder.NoJogo("version.dll");
        }

        [Fact]
        public void DllDesconhecida_SeguraElaEQuemDependeDela()
        {
            _folder.NoJogo("Mods/Utils.dll");
            foreach (string id in new[] { "Utils", "Interface", "Solto" }) Add(id, Situacao.Diferente);
            _catalog.Mod("Interface").Dependencias.Add("Utils");
            var status = Setup().Check(_folder.Jogo);
            Assert.Equal(new[] { "Utils", "Interface" }, status.Held.Select(e => e.Mod.Id));
            Assert.Equal(new[] { "Solto" }, status.Pending.Select(e => e.Mod.Id));
            Assert.Equal(3, Setup().Check(_folder.Jogo, includeHeld: true).Pending.Count);
        }

        [Fact]
        public void ReleaseAntigoCopiadoAMao_PodeSerAtualizado()
        {
            string sha = Rede.Sha256(_folder.NoJogo("Mods/Utils.dll"));
            Rede.ReadReleases = (repo, page) => "[{\"assets\":[{\"name\":\"Utils.dll\",\"digest\":\"sha256:" + sha + "\"}]}]";
            Add("Utils", Situacao.Diferente);
            Assert.Single(Setup().Check(_folder.Jogo).Pending);
        }

        [Fact]
        public void FalhaNaTroca_DevolveTudoComoEstava()
        {
            InstallMelon();
            _folder.NoJogo("Mods/Utils.dll");
            Add("Utils", Situacao.Atualizacao);
            Add("Extra", Situacao.Atualizacao);
            var setup = Setup();
            setup.InstallMod = (mod, file, folder, registry, log) =>
            {
                if (mod.Mod.Id == "Extra") throw new IOException("em uso");
                Instalacao.InstallFile(mod, file, folder, registry, log);
            };
            var status = setup.Check(_folder.Jogo, includeHeld: true);
            Assert.True(status.NeedsMelon);
            Assert.Throws<IOException>(() => setup.Apply(status, (done, total) => { }));
            Assert.Equal("Mods/Utils.dll", File.ReadAllText(InGame("Mods/Utils.dll")));
            Assert.Equal("version.dll", File.ReadAllText(InGame("version.dll")));
            Assert.True(File.Exists(InGame("MelonLoader/net6/MelonLoader.dll")));
            Assert.Empty(Registro.Abrir(_folder.Jogo).Mods);
            Assert.False(UpdateBackup.CanRollBack(_folder.Jogo));
        }

        [Fact]
        public void FalhaNoDownload_NaoMexeEmNada()
        {
            _folder.NoJogo("Mods/Utils.dll");
            Add("Utils", Situacao.Atualizacao);
            Add("Extra", Situacao.Atualizacao);
            var setup = Setup();
            var download = setup.DownloadMod;
            string first = null;
            setup.DownloadMod = (mod, log) => mod.Mod.Id == "Extra" ? throw new IOException("caiu") : first = download(mod, log);
            Assert.Throws<IOException>(() => setup.Apply(setup.Check(_folder.Jogo, includeHeld: true), (done, total) => { }));
            Assert.Equal("Mods/Utils.dll", File.ReadAllText(InGame("Mods/Utils.dll")));
            Assert.False(File.Exists(first));
        }

        [Fact]
        public void VoltarDeVersao_NaoReinstalaAMesma_MasAceitaAProxima()
        {
            InstallMelon();
            _catalog.MelonSha256 = "melon-novo";
            string dll = _folder.NoJogo("Mods/Utils.dll");
            _folder.Registro("{\"mods\":{\"Utils\":{\"versao\":\"0.9\",\"arquivos\":{\"Mods/Utils.dll\":\"" + Rede.Sha256(dll) + "\"}}}}");
            Add("Utils", Situacao.Atualizacao);
            string published = "aaa";
            var setup = Setup();
            setup.Evaluate = (mod, folder, registry, build) => new EstadoMod
            {
                Mod = mod, Situacao = Situacao.Atualizacao, Instalado = registry.Mods["Utils"], Remoto = new Lancamento { Versao = "1.0", Sha256 = published },
            };
            setup.Apply(setup.Check(_folder.Jogo), (done, total) => { });
            Assert.Equal("Utils novo", File.ReadAllText(dll));
            // A troca do MelonLoader levou a DLL dele, e a versão nova de mentira só tem o version.dll.
            _folder.NoJogo("MelonLoader/net6/MelonLoader.dll");

            Assert.True(UpdateBackup.CanRollBack(_folder.Jogo));
            UpdateBackup.RollBack(_folder.Jogo, _log.Add);
            Assert.Equal("Mods/Utils.dll", File.ReadAllText(dll));
            var status = setup.Check(_folder.Jogo);
            Assert.True(status.IsComplete && status.HoldsMelon && status.HoldsUpdates);
            Assert.Single(status.Held);
            published = "bbb";
            Assert.Single(setup.Check(_folder.Jogo).Pending);
        }

        [Fact]
        public void SemRede_NaoTrocaOMelonPeloDoCatalogoEmbutido()
        {
            InstallMelon();
            Assert.True(Setup().Check(_folder.Jogo).NeedsMelon);
            _catalog.Fonte = Catalogo.EmbeddedSource;
            Assert.False(Setup().Check(_folder.Jogo).NeedsMelon);
        }

        [Fact]
        public void Dotnet_VaiParaAPastaDoMelon_EFaltarNaoImpede()
        {
            _catalog.RuntimeUrl = "https://x/y.zip";
            var setup = Setup();
            var status = setup.Check(_folder.Jogo);
            Assert.True(status.NeedsRuntime);
            setup.Apply(status, (done, total) => { });
            Assert.Equal(new[] { "melon", "dotnet" }, _calls);
            Assert.True(File.Exists(InGame("MelonLoader/Dependencies/dotnet/dotnet.exe")));
            Assert.Equal(new[] { "dotnet" }, Directory.GetDirectories(InGame("MelonLoader/Dependencies")).Select(Path.GetFileName));
            Assert.False(setup.Check(_folder.Jogo).NeedsRuntime);

            Directory.Delete(InGame("MelonLoader"), true);
            setup.DownloadRuntime = (catalog, log) => _folder.Zip("outra/dotnet.exe");
            setup.Apply(setup.Check(_folder.Jogo), (done, total) => { });
            Assert.False(Instalacao.HasRuntime(_folder.Jogo));
            setup.DownloadRuntime = (catalog, log) => throw new IOException("caiu");
            setup.Apply(setup.Check(_folder.Jogo), (done, total) => { });
            Assert.False(Instalacao.HasRuntime(_folder.Jogo));
        }

        [Fact]
        public void Catalogo_DotnetSoComHttpsEHash()
        {
            string Json(string url, string sha) => "{\"melonloader\":{\"dotnet\":{\"url\":\"" + url + "\",\"sha256\":\"" + sha + "\"}}}";
            string hash = new string('a', 64);
            Assert.Equal(hash, Catalogo.Ler(Json("https://x/y.zip", hash)).RuntimeSha256);
            Assert.Null(Catalogo.Ler(Json("http://x/y.zip", hash)).RuntimeUrl);
            Assert.Null(Catalogo.Ler(Json("https://x/y.zip", "abc")).RuntimeUrl);
            Assert.NotNull(Catalogo.Ler(File.ReadAllText(CatalogFile())).RuntimeUrl);
        }

        static string CatalogFile()
        {
            string folder = AppDomain.CurrentDomain.BaseDirectory;
            while (!File.Exists(Path.Combine(folder, "catalogo.json"))) folder = Path.GetDirectoryName(folder);
            return Path.Combine(folder, "catalogo.json");
        }

        [Fact]
        public void TudoEmDia_FicaCompleto()
        {
            Add("Utils", Situacao.Atualizado);
            _catalog.MelonVersao = null;
            Directory.CreateDirectory(Path.Combine(_folder.Jogo, "MelonLoader", "Il2CppAssemblies"));
            var status = Setup().Check(_folder.Jogo);
            Assert.True(status.IsComplete);
            Assert.False(status.FirstLaunchPending);
        }

        [Fact]
        public void Atualizar_GuardaCopiaSoDoArquivoTrocadoAMao()
        {
            string changed = _folder.NoJogo("Mods/A.dll"), original = _folder.NoJogo("Mods/B.dll"), noHash = _folder.NoJogo("Mods/C.dll");
            var item = new Registro.Item();
            item.Arquivos["Mods/A.dll"] = "outro";
            item.Arquivos["Mods/B.dll"] = Rede.Sha256(original);
            item.Arquivos["Mods/C.dll"] = null;
            var state = new EstadoMod { Mod = new ModDoCatalogo { Id = "Pacote", Nome = "Pacote", Origem = new Origem { Arquivo = "p.zip" } }, Instalado = item };
            Assert.True(Instalacao.WasChangedByHand(state, _folder.Jogo));

            string zip = _folder.Zip("Mods/A.dll", "Mods/B.dll", "Mods/C.dll");
            File.WriteAllText(changed, "build local");
            state.Remoto = new Lancamento { Versao = "2.0", Url = new Uri(zip).AbsoluteUri };
            Instalacao.Instalar(state, _folder.Jogo, Registro.Abrir(_folder.Jogo), _log.Add);

            string kept = Path.Combine(_folder.Jogo, "UserData", "pbsu-loader", "substituidos", "Mods");
            Assert.Equal(new[] { "A.dll" }, Directory.GetFiles(kept).Select(Path.GetFileName));
            Assert.Equal("build local", File.ReadAllText(Path.Combine(kept, "A.dll")));
            Assert.Equal("Mods/A.dll", File.ReadAllText(changed));

            // Repetir com o registro antigo é o que acontece quando a extração para no meio.
            Instalacao.Instalar(state, _folder.Jogo, Registro.Abrir(_folder.Jogo), _log.Add);
            Assert.Equal("build local", File.ReadAllText(Path.Combine(kept, "A.dll")));
        }

        [Fact]
        public void Servicos_SomamOEspacoEValidamAPasta()
        {
            var services = new LauncherServices(new string[0], new LauncherLog(Path.Combine(_folder.Raiz, "l.log")));
            _catalog.Package = new GamePackage(new[] { "https://a/b" }, 100, 200, new string('a', 64), "J");
            var space = services.SpaceFor(_catalog, _folder.Raiz);
            Assert.Equal(300 + GamePackage.ExtraSpace, space.Required);
            Assert.Equal(100, space.PackageSize);
            Assert.True(space.Available > 0);
            Assert.Null(services.SpaceFor(_catalog, @"Q:\x").Available);
            Assert.False(services.IsGameFolder(_catalog, _folder.Jogo));
            Assert.False(services.IsGameRunning(_catalog, _folder.Jogo));
            Assert.Contains("PBSLoader", services.SuggestFolder(_catalog));
        }
    }
}
