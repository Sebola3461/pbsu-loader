using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using Xunit;

namespace PbsuLoader.Testes
{
    [Collection("PastaDeConfianca")]
    public sealed class LauncherServicesTests : IDisposable
    {
        readonly PastaDeTeste _folder = new PastaDeTeste();
        readonly Func<string, int, string> _readReleases = Rede.ReadReleases;
        readonly string _config = Config.Arquivo, _trust = Instalacao.PastaDeConfianca;
        readonly List<string> _releases = new List<string>();
        readonly Catalogo _catalog = new Catalogo();
        readonly LauncherServices _services;

        public LauncherServicesTests()
        {
            Config.Arquivo = Path.Combine(_folder.Raiz, "config", "config.txt");
            Instalacao.PastaDeConfianca = Path.Combine(_folder.Raiz, "confianca");
            Rede.ReadReleases = (repo, page) => "[" + string.Join(",", _releases) + "]";
            Rede.EsquecerReleases();
            _folder.NoJogo("GameAssembly.dll");
            _catalog.Mods.Add(new ModDoCatalogo { Id = "Utils", Nome = "Utils", Obrigatorio = true, Origem = new Origem { Repo = "a/b", Arquivo = "Utils.dll" } });
            _services = new LauncherServices(new string[0], new LauncherLog(Path.Combine(_folder.Raiz, "l.log"))) { Desktop = _folder.Raiz, LauncherFile = typeof(Programa).Assembly.Location };
        }

        public void Dispose()
        {
            Config.Arquivo = _config;
            Instalacao.PastaDeConfianca = _trust;
            Rede.ReadReleases = _readReleases;
            Rede.EsquecerReleases();
            _folder.Dispose();
        }

        void Publish(string version)
        {
            string file = _folder.Temporary("Utils " + version);
            _releases.Add("{\"tag_name\":\"v" + version + "\",\"assets\":[{\"name\":\"Utils.dll\",\"digest\":\"sha256:" + Rede.Sha256(file)
                + "\",\"browser_download_url\":\"" + new Uri(file).AbsoluteUri + "\"}]}");
            Rede.EsquecerReleases();
        }

        SetupStatus Check(bool includeHeld = false) => _services.CheckSetup(_catalog, _folder.Jogo, includeHeld);
        void Update() => _services.ApplySetup(_catalog, Check(), (done, total) => { });
        string Installed => File.ReadAllText(Path.Combine(_folder.Jogo, "Mods", "Utils.dll"));

        [Fact]
        public void InstalaAtualizaVoltaEAtualizaDeNovoAPedido()
        {
            Publish("1.0");
            Update();
            Assert.Equal("Utils 1.0", Installed);
            Assert.False(Check().CanRollBack);
            Publish("1.1");
            Assert.Equal(Situacao.Atualizacao, Assert.Single(Check().Pending).Situacao);
            Update();
            Assert.Equal("Utils 1.1", Installed);
            Assert.True(Check().IsComplete && Check().CanRollBack);

            _services.RollBack(_folder.Jogo);
            Assert.Equal("Utils 1.0", Installed);
            Assert.True(Check().IsComplete && Check().HoldsUpdates);
            _services.ApplySetup(_catalog, Check(includeHeld: true), (done, total) => { });
            Assert.Equal("Utils 1.1", Installed);
            Assert.Empty(Check().Held);
        }

        [Fact]
        public void AtualizarTudoQueFalha_NaoEsqueceAVersaoRecusada()
        {
            Publish("1.0");
            Update();
            Publish("1.1");
            Update();
            _services.RollBack(_folder.Jogo);
            var status = Check(includeHeld: true);
            status.Pending[0].Remoto.Url = new Uri(Path.Combine(_folder.Raiz, "sumiu")).AbsoluteUri;
            Assert.ThrowsAny<Exception>(() => _services.ApplySetup(_catalog, status, (done, total) => { }));
            Assert.Single(Check().Held);
        }

        [Fact]
        public void ObrigatorioNovo_SaiJuntoAoVoltarDeVersao()
        {
            Publish("1.0");
            Update();
            Publish("1.1");
            string extra = _folder.Temporary("Extra 1.0");
            _releases.Add("{\"tag_name\":\"v1.0\",\"assets\":[{\"name\":\"Extra.dll\",\"digest\":\"sha256:" + Rede.Sha256(extra) + "\",\"browser_download_url\":\"" + new Uri(extra).AbsoluteUri + "\"}]}");
            Rede.EsquecerReleases();
            _catalog.Mods.Add(new ModDoCatalogo { Id = "Extra", Nome = "Extra", Obrigatorio = true, Origem = new Origem { Repo = "a/b", Arquivo = "Extra.dll" } });
            Update();
            _services.RollBack(_folder.Jogo);
            Assert.False(File.Exists(Path.Combine(_folder.Jogo, "Mods", "Extra.dll")));
            Assert.True(Check().IsComplete);
            Assert.Equal(2, Check().Held.Count);
        }

        [Fact]
        public void Silencioso_SegueAsMesmasRegras()
        {
            Publish("1.0");
            Update();
            Publish("1.1");
            Update();
            _services.RollBack(_folder.Jogo);
            _folder.NoJogo("Proton Bus Simulator.exe");
            string catalog = Path.Combine(_folder.Raiz, "catalogo.json");
            File.WriteAllText(catalog, "{\"mods\":[{\"id\":\"Utils\",\"nome\":\"Utils\",\"repo\":\"a/b\",\"arquivo\":\"Utils.dll\",\"obrigatorio\":true}]}");
            Environment.SetEnvironmentVariable("PBSU_CATALOGO", catalog);
            Environment.SetEnvironmentVariable("PBSU_CATALOGO_COMUNIDADE", catalog);
            try
            {
                Assert.Equal(0, Silencioso.Rodar(new[] { "--silencioso", _folder.Jogo }));
                Assert.Equal("Utils 1.0", Installed);
                Assert.Equal(2, Silencioso.Rodar(new[] { "--silencioso", _folder.Raiz }));
            }
            finally
            {
                Environment.SetEnvironmentVariable("PBSU_CATALOGO", null);
                Environment.SetEnvironmentVariable("PBSU_CATALOGO_COMUNIDADE", null);
            }
        }

        [Fact]
        public void BuildDoJogador_SoSaiAPedido_EComCopia()
        {
            Publish("1.0");
            Update();
            File.WriteAllText(Path.Combine(_folder.Jogo, "Mods", "Utils.dll"), "minha");
            var status = Check();
            Assert.Contains("trocado fora", Assert.Single(status.Held).Detalhe);
            Assert.True(status.IsComplete);
            Update();
            Assert.Equal("minha", Installed);
            _services.ApplySetup(_catalog, Check(includeHeld: true), (done, total) => { });
            Assert.Equal("Utils 1.0", Installed);
            Assert.Equal("minha", File.ReadAllText(Path.Combine(_folder.Jogo, "UserData", "pbsu-loader", "substituidos", "Mods", "Utils.dll")));
        }

        [Fact]
        public void DllCopiadaAMao_ReleaseAtualEAdotado_ArquivoApagadoVolta()
        {
            Publish("1.0");
            File.WriteAllText(_folder.NoJogo("Mods/Utils.dll"), "Utils 1.0");
            Assert.Equal(Situacao.Atualizado, Instalacao.Avaliar(_catalog.Mods[0], _folder.Jogo, Registro.Abrir(_folder.Jogo), false).Situacao);
            Update();
            File.Delete(Path.Combine(_folder.Jogo, "Mods", "Utils.dll"));
            Assert.Contains("faltam", Assert.Single(Check().Pending).Detalhe);
            Update();
            Assert.Equal("Utils 1.0", Installed);
        }

        [Fact]
        public void SemRede_OQueEstaInstaladoContinuaPronto()
        {
            Publish("1.0");
            Update();
            Rede.EsquecerReleases();
            Rede.ReadReleases = (repo, page) => throw new WebException("sem rede");
            Assert.True(Check().IsComplete);
            Directory.Delete(Path.Combine(_folder.Jogo, "Mods"), true);
            Assert.Equal(new[] { "Utils" }, Check().Unavailable);
        }

        [Fact]
        public void BuildLocalEOrigemExterna_SaoAvaliados()
        {
            var registry = Registro.Abrir(_folder.Jogo);
            string build = _folder.Temporary("build");
            var state = Instalacao.Avaliar(_catalog.Mods[0], _folder.Jogo, registry, false, build);
            Assert.Equal(Situacao.NaoInstalado, state.Situacao);
            Instalacao.Instalar(state, _folder.Jogo, registry, line => { });
            Assert.Equal("build", Installed);
            Assert.True(File.Exists(build));
            Assert.Equal(Situacao.LocalAtualizado, Instalacao.Avaliar(_catalog.Mods[0], _folder.Jogo, registry, false, build).Situacao);

            var external = new ModDoCatalogo { Id = "fora", Nome = "fora", Origem = new Origem { Url = new Uri(_folder.Temporary("x")).AbsoluteUri, Arquivo = "Fora.dll" } };
            state = Instalacao.Avaliar(external, _folder.Jogo, registry, false);
            Assert.True(state.PrecisaBaixar);
            Instalacao.Instalar(state, _folder.Jogo, registry, line => { });
            Assert.Equal(Situacao.Atualizado, Instalacao.Avaliar(external, _folder.Jogo, registry, false).Situacao);
        }

        [Fact]
        public void AtalhoEEscolhaDeMods_PassamPelosServicos()
        {
            _folder.NoJogo("Mods/Meu.dll");
            Assert.False(Check().HasShortcut);
            _services.CreateShortcut(_catalog, _folder.Jogo);
            Assert.True(Check().HasShortcut);
            var selection = new ModSelection(_services.ListMods(_catalog, _folder.Jogo));
            selection.SetAll(false);
            _services.ApplyMods(_folder.Jogo, selection);
            Assert.False(Assert.Single(_services.ListMods(_catalog, _folder.Jogo)).Enabled);
        }
    }
}
