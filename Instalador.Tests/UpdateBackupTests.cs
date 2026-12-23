using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class UpdateBackupTests : IDisposable
    {
        readonly PastaDeTeste _folder = new PastaDeTeste();
        readonly List<string> _log = new List<string>();
        readonly string _dll, _melon;

        public UpdateBackupTests()
        {
            _dll = _folder.NoJogo("Mods/A.dll");
            _melon = _folder.NoJogo("MelonLoader/net6/MelonLoader.dll");
            _folder.NoJogo("version.dll");
            _folder.Registro("{\"mods\":{}}");
        }

        public void Dispose() => _folder.Dispose();

        UpdateBackup Update(bool melon = false)
        {
            var backup = UpdateBackup.Create(_folder.Jogo, new[] { "Mods/A.dll", "UserLibs/nova.dll" }, new Dictionary<string, string> { ["A"] = "sha-novo" }, true, melon);
            if (melon) _folder.NoJogo("MelonLoader/net6/Novo.dll");
            File.WriteAllText(_dll, "nova");
            _folder.NoJogo("UserLibs/nova.dll");
            _folder.Registro("{\"mods\":{\"A\":{}}}");
            return backup;
        }

        void AssertOldFiles()
        {
            Assert.Equal("Mods/A.dll", File.ReadAllText(_dll));
            Assert.False(File.Exists(Path.Combine(_folder.Jogo, "UserLibs", "nova.dll")));
            Assert.Empty(Registro.Abrir(_folder.Jogo).Mods);
            Assert.False(Directory.Exists(Path.Combine(_folder.Jogo, "UserData", "pbsu-loader", "anterior")));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ProcessoMortoNoMeio_VoltaNaProximaAbertura(bool melon)
        {
            Update(melon);
            Assert.Equal(!melon, File.Exists(_melon));
            UpdateBackup.UndoInterrupted(_folder.Jogo, _log.Add);
            AssertOldFiles();
            Assert.True(File.Exists(_melon));
            Assert.False(File.Exists(Path.Combine(_folder.Jogo, "MelonLoader", "net6", "Novo.dll")));
            Assert.Single(_log);
            UpdateBackup.UndoInterrupted(_folder.Jogo, _log.Add);
            Assert.Single(_log);
        }

        [Fact]
        public void AtualizacaoConcluida_NaoEDesfeitaSozinha_EPodeVoltar()
        {
            Update().Complete();
            UpdateBackup.UndoInterrupted(_folder.Jogo, _log.Add);
            Assert.Equal("nova", File.ReadAllText(_dll));
            Assert.True(UpdateBackup.CanRollBack(_folder.Jogo));
            UpdateBackup.RollBack(_folder.Jogo, _log.Add);
            AssertOldFiles();
            Assert.Equal("sha-novo", UpdateBackup.Refused(_folder.Jogo)["A"]);
            Assert.False(UpdateBackup.CanRollBack(_folder.Jogo));
            Assert.Throws<InvalidOperationException>(() => UpdateBackup.RollBack(_folder.Jogo, _log.Add));
            UpdateBackup.ForgetRefused(_folder.Jogo);
            Assert.Empty(UpdateBackup.Refused(_folder.Jogo));
        }

        [Fact]
        public void ModsMudaramDepois_NaoOfereceVoltar()
        {
            Update().Complete();
            _folder.Registro("{\"mods\":{\"A\":{},\"B\":{}}}");
            Assert.False(UpdateBackup.CanRollBack(_folder.Jogo));
        }

        [Fact]
        public void DllTrocadaDepoisDaAtualizacao_NaoOfereceVoltar()
        {
            Update().Complete();
            File.WriteAllText(_dll, "build do jogador");
            Assert.False(UpdateBackup.CanRollBack(_folder.Jogo));
        }

        [Fact]
        public void VoltaInterrompida_TerminaNaProximaAbertura()
        {
            Update().Complete();
            using (new FileStream(_dll, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<Exception>(() => UpdateBackup.RollBack(_folder.Jogo, _log.Add));
            Assert.Equal("nova", File.ReadAllText(_dll));
            UpdateBackup.UndoInterrupted(_folder.Jogo, _log.Add);
            AssertOldFiles();
            Assert.Equal("sha-novo", UpdateBackup.Refused(_folder.Jogo)["A"]);
        }

        [Fact]
        public void ArquivosIlegiveis_ContamComoAusentes()
        {
            File.WriteAllText(_folder.NoJogo("UserData/pbsu-loader/recusadas.json"), "{\"A\":");
            File.WriteAllText(_folder.NoJogo("UserData/pbsu-loader/anterior/copia.json"), "");
            Assert.Empty(UpdateBackup.Refused(_folder.Jogo));
            Assert.False(UpdateBackup.CanRollBack(_folder.Jogo));
            UpdateBackup.UndoInterrupted(_folder.Jogo, _log.Add);
            Assert.Empty(_log);
        }

        [Fact]
        public void PrimeiraInstalacao_NaoTemParaOndeVoltar()
        {
            UpdateBackup.Create(_folder.Jogo, new[] { "Mods/B.dll" }, new Dictionary<string, string> { ["B"] = "x" }, false, false).Complete();
            Assert.False(UpdateBackup.CanRollBack(_folder.Jogo));
        }

        [Fact]
        public void ListaAdulterada_NaoApagaForaDoJogo()
        {
            string manifest = _folder.NoJogo("UserData/pbsu-loader/anterior/copia.json");
            File.WriteAllText(manifest, "{\"concluida\":false,\"criados\":[\"../fora.txt\",\"C:/Windows/x.dll\"]}");
            UpdateBackup.UndoInterrupted(_folder.Jogo, _log.Add);
            Assert.True(File.Exists(_folder.ArquivoFora));
            Assert.Throws<InvalidDataException>(() => UpdateBackup.Create(_folder.Jogo, new[] { "../fora.txt" }, new Dictionary<string, string>(), false, false));
        }
    }
}
