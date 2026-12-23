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
        readonly Catalogo _catalog = new Catalogo { MelonVersao = "0.7.3" };

        public RequiredSetupTests()
        {
            Instalacao.PastaDeConfianca = Path.Combine(_folder.Raiz, "confianca");
            _folder.NoJogo("GameAssembly.dll");
        }

        public void Dispose()
        {
            Instalacao.PastaDeConfianca = _trustFolder;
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
            InstallMelon = (catalog, folder, log) => _calls.Add("melon"),
            InstallMod = (mod, folder, registry, log) => _calls.Add(mod.Mod.Id),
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
            Assert.False(status.ReplacesFilesChangedByHand);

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

        [Fact]
        public void DllTrocadaAMao_ApareceNoEstado()
        {
            _folder.NoJogo("Mods/Utils.dll");
            Add("Utils", Situacao.Diferente);
            Assert.True(Setup().Check(_folder.Jogo).ReplacesFilesChangedByHand);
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
