using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class ModActivationTests : IDisposable
    {
        readonly PastaDeTeste _folder = new PastaDeTeste();
        readonly List<string> _log = new List<string>();
        readonly Catalogo _catalog = new Catalogo();

        public ModActivationTests()
        {
            Add("Base", "Base.dll", required: true);
            Add("Pacote", "Pacote.zip", required: true);
        }

        public void Dispose() => _folder.Dispose();

        ModDoCatalogo Add(string id, string file, bool required = false, params string[] requires)
        {
            var mod = new ModDoCatalogo { Id = id, Nome = id, Descricao = "faz algo", Obrigatorio = required, Origem = new Origem { Repo = "a/b", Arquivo = file }, Dependencias = requires.ToList() };
            _catalog.Mods.Add(mod);
            return mod;
        }

        IReadOnlyList<OptionalMod> List() => ModActivation.List(_catalog, _folder.Jogo);
        bool InMods(string file) => File.Exists(Path.Combine(_folder.Jogo, "Mods", file));

        [Fact]
        public void Lista_SoOpcionais_LigadosEDesligados()
        {
            foreach (string file in new[] { "Base.dll", "Pacote.dll", "Pacote.dll.bak-2026", "Meu.dll", "Outro.dll.disabled", "leia.txt" }) _folder.NoJogo("Mods/" + file);
            Add("graficos", "Meu.dll");
            var mods = List();
            Assert.Equal(new[] { "graficos", "Outro" }, mods.Select(m => m.Name));
            Assert.Equal(new[] { true, false }, mods.Select(m => m.Enabled));
            Assert.Equal("faz algo", mods[0].Description);
        }

        [Fact]
        public void ObrigatorioDesligadoAMao_ContinuaForaDaLista()
        {
            _folder.NoJogo("Mods/Base.dll.disabled");
            Assert.Empty(List());
        }

        [Fact]
        public void SemPastaDeMods_ListaVazia()
        {
            Directory.Delete(Path.Combine(_folder.Jogo, "Mods"));
            Assert.Empty(List());
        }

        [Fact]
        public void ModComDuasDlls_ApareceUmaVezEDesligaAsDuas()
        {
            _folder.NoJogo("Mods/A.dll");
            _folder.NoJogo("Mods/B.dll");
            _folder.Registro("{\"mods\":{\"duplo\":{\"versao\":\"1.2\",\"arquivos\":{\"Mods/A.dll\":\"x\",\"Mods/B.dll\":\"y\"}}}}");
            var mod = Assert.Single(List());
            Assert.Equal("1.2", mod.Version);
            ModActivation.Apply(_folder.Jogo, new[] { mod }, new string[0], _log.Add);
            Assert.False(InMods("A.dll") || InMods("B.dll"));
            Assert.False(Assert.Single(List()).Enabled);
            ModActivation.Apply(_folder.Jogo, List(), new[] { "duplo" }, _log.Add);
            Assert.True(InMods("A.dll") && InMods("B.dll"));
            Assert.Equal(2, _log.Count);
        }

        [Fact]
        public void Desligar_ComSobraDeCopiaAntiga_GuardaASobra()
        {
            File.WriteAllText(_folder.NoJogo("Mods/Meu.dll"), "nova");
            File.WriteAllText(_folder.NoJogo("Mods/Meu.dll.disabled"), "velha");
            ModActivation.Apply(_folder.Jogo, List(), new string[0], _log.Add);
            Assert.Equal("nova", File.ReadAllText(Path.Combine(_folder.Jogo, "Mods", "Meu.dll.disabled")));
            Assert.Equal("velha", File.ReadAllText(Path.Combine(_folder.Jogo, "UserData", "pbsu-loader", "substituidos", "Mods", "Meu.dll.disabled")));
        }

        [Fact]
        public void Selecao_LevaOsRequisitosEOsDependentes()
        {
            foreach (string id in new[] { "A", "B", "C", "D" }) _folder.NoJogo("Mods/" + id + ".dll");
            Add("A", "A.dll");
            Add("B", "B.dll", false, "A", "Base");
            Add("C", "C.dll", false, "B");
            Add("D", "D.dll");
            var selection = new ModSelection(List());
            Assert.Equal(new[] { "A" }, selection.Mods.Single(m => m.Id == "B").Requires);
            Assert.False(selection.HasChanges);
            selection.Set("A", false);
            Assert.Equal(new[] { "D" }, selection.EnabledIds);
            Assert.True(selection.HasChanges);
            selection.Set("C", true);
            Assert.Equal(new[] { "A", "B", "C", "D" }, selection.EnabledIds.OrderBy(i => i));
            Assert.False(selection.HasChanges);
            selection.SetAll(false);
            Assert.Empty(selection.EnabledIds);
        }

        [Fact]
        public void PacoteDesligado_ComDllNova_ContinuaTodoDesligado()
        {
            var mod = Add("Dupla", "Dupla.zip");
            string file = _folder.NoJogo("Mods/A.dll");
            _folder.Registro("{\"mods\":{\"Dupla\":{\"versao\":\"1.0\",\"arquivos\":{\"Mods/A.dll\":\"" + Rede.Sha256(file) + "\"}}}}");
            ModActivation.Apply(_folder.Jogo, List(), new string[0], _log.Add);
            var registry = Registro.Abrir(_folder.Jogo);
            var state = new EstadoMod { Mod = mod, Instalado = registry.Mods["Dupla"], Remoto = new Lancamento { Versao = "2.0", Url = new Uri(_folder.Zip("Mods/A.dll", "Mods/B.dll")).AbsoluteUri } };
            Instalacao.Instalar(state, _folder.Jogo, registry, _log.Add);
            Assert.False(InMods("A.dll") || InMods("B.dll"));
            Assert.Equal(2, Assert.Single(List()).Files.Count);
        }

        [Fact]
        public void ModDesligado_AtualizaERemoveSemReligar()
        {
            var mod = Add("Meu", "Meu.dll");
            string file = _folder.NoJogo("Mods/Meu.dll");
            _folder.Registro("{\"mods\":{\"Meu\":{\"versao\":\"1.0\",\"sha256\":\"a\",\"arquivos\":{\"Mods/Meu.dll\":\"" + Rede.Sha256(file) + "\"}}}}");
            ModActivation.Apply(_folder.Jogo, List(), new string[0], _log.Add);

            var registry = Registro.Abrir(_folder.Jogo);
            var state = new EstadoMod
            {
                Mod = mod, Instalado = registry.Mods["Meu"],
                Remoto = new Lancamento { Versao = "2.0", Url = new Uri(_folder.Temporary("nova")).AbsoluteUri },
            };
            Assert.False(Instalacao.HasMissingFiles(state, _folder.Jogo));
            Instalacao.Instalar(state, _folder.Jogo, registry, _log.Add);
            Assert.False(InMods("Meu.dll"));
            Assert.Equal("nova", File.ReadAllText(Path.Combine(_folder.Jogo, "Mods", "Meu.dll.disabled")));

            state.Instalado = registry.Mods["Meu"];
            Instalacao.Remover(state, _folder.Jogo, registry, _log.Add);
            Assert.Empty(Directory.GetFiles(Path.Combine(_folder.Jogo, "Mods")));
        }
    }
}
