using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class ModsWindowTests
    {
        static void WithWindow(ModSelection selection, Action<ModsWindow> test)
        {
            ExceptionDispatchInfo failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var window = new ModsWindow(selection, new LauncherText(UiLanguage.Portuguese)) { Opacity = 0 })
                    {
                        window.Show();
                        test(window);
                    }
                }
                catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "a janela travou");
            failure?.Throw();
        }

        static ModSelection Mods() => new ModSelection(new[]
        {
            new OptionalMod { Id = "a", Name = "Gráficos", Version = "1.0", Description = "luz", Enabled = true },
            new OptionalMod { Id = "b", Name = "Extra", Version = "", Description = "", Enabled = true, Requires = new[] { "a" } },
        });

        [Fact]
        public void Desmarcar_LevaQuemDependeEAtualizaAsCaixas()
        {
            var selection = Mods();
            WithWindow(selection, window =>
            {
                Assert.Equal("Gráficos  ·  1.0", window.Boxes["a"].Text);
                window.Boxes["a"].Checked = false;
                Assert.False(window.Boxes["b"].Checked);
                window.Boxes["b"].Checked = true;
                Assert.True(window.Boxes["a"].Checked);
                Assert.Equal(DialogResult.OK, window.SaveButton.DialogResult);
            });
            Assert.False(selection.HasChanges);
        }

        [Fact]
        public void SemMods_NaoOfereceSalvar() => WithWindow(new ModSelection(new OptionalMod[0]), window =>
        {
            Assert.False(window.SaveButton.Visible);
            Assert.Empty(window.Boxes);
        });
    }
}
