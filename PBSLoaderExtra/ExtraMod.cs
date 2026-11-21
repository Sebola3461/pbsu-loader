using System;
using System.IO;
using System.Reflection;
using MelonLoader;
using PBSLoaderCommonUtils;

[assembly: MelonInfo(typeof(Extra.ExtraMod), "PBSLoaderExtra", Extra.Pacotes.Versao, "nzrn")]
[assembly: MelonGame(null, "Proton Bus Simulator")]
[assembly: MelonAdditionalDependencies("PBSLoaderCommonUtils", "PBSLoaderCommonInterface")]

namespace Extra
{
    public sealed class ExtraMod : MelonMod
    {
        internal const string Name = "PBSLoaderExtra";
        internal static MelonPreferences_Entry<bool> DevMode;
        // Logger próprio: o log chamado de dentro de um gancho da Utils sairia com o nome dela.
        internal static readonly MelonLogger.Instance Log = new(Name);
        internal static string UserData => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, Name);

        static ExtraMod()
        {
            // O Tomlyn vai embutido no DLL; o resolver precisa existir antes do primeiro tipo dele ser carregado.
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbedded;
        }

        static Assembly _tomlyn;

        static Assembly ResolveEmbedded(object sender, ResolveEventArgs args)
        {
            if (!args.Name.StartsWith("Tomlyn,", StringComparison.Ordinal)) return null;
            if (_tomlyn != null) return _tomlyn;
            using var s = typeof(ExtraMod).Assembly.GetManifestResourceStream("Extra.Tomlyn.dll");
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return _tomlyn = Assembly.Load(ms.ToArray());
        }

        public override void OnInitializeMelon()
        {
            var cat = MelonPreferences.CreateCategory(Name, "PBSLoader Extra");
            DevMode = cat.CreateEntry("ModoDesenvolvedor", false, "Modo desenvolvedor",
                "Recarrega pacote.toml e texturas ao salvar, mostra avisos de pacote e liga o lab (UserData/PBSLoaderExtra/lab).");
            if (!Sdk.Requer("2.3", Name)) return;

            // Sem foco a Unity para o Update e o lab não responde.
            if (DevMode.Value) UnityEngine.Application.runInBackground = true;
            PBSLoaderCommonUtils.Entrada.Atalhos.Registrar(Name, "vista", "Vista de validação (modo desenvolvedor)", "Ctrl+Alt+V",
                () => { if (DevMode.Value) Runtime.DebugView.Next(); });
            Runtime.BusPackage.Install();
            // O bundle sobe no primeiro quadro: no OnInitializeMelon o carregador de assets do motor ainda não está pronto.
            bool bundleTried = false;
            Sdk.Quadro += () => { if (!bundleTried) { bundleTried = true; Sdk.Seguro(() => Runtime.ShaderBundle.Load(), "Extra.Shaders"); } };
            Sdk.Quadro += () => Sdk.Seguro(Runtime.BusPackage.Frame, "Extra.Pacote");
            Sdk.Quadro += () => Sdk.Seguro(Runtime.ExtraProbes.Frame, "Extra.Sondas");
            bool labOn = false;
            Sdk.Quadro += () =>
            {
                if (DevMode.Value)
                {
                    labOn = true;
                    // O jogo volta a desligar runInBackground em algum ponto; sem ele, o lab para quando a janela perde o foco.
                    if (!UnityEngine.Application.runInBackground) UnityEngine.Application.runInBackground = true;
                    Sdk.Seguro(Runtime.Lab.Frame, "Extra.Lab");
                }
                else if (labOn) { labOn = false; Sdk.Seguro(Runtime.Lab.Stop, "Extra.Lab"); }
            };
            Sdk.QuadroTardio += () => Sdk.Seguro(Runtime.Rig.LateFrame, "Extra.Rig");
            Sdk.QuadroTardio += () => { if (DevMode.Value) Sdk.Seguro(Runtime.Lab.LateFrame, "Extra.Lab"); };
            LoggerInstance.Msg($"PBSLoaderExtra {Pacotes.Versao} (modo desenvolvedor {(DevMode.Value ? "ligado" : "desligado")})");
        }

        public override void OnLateInitializeMelon()
        {
            try { PBSLoaderCommonInterface.PainelMods.Nome(Name, "PBSLoader Extra"); }
            catch (Exception e) { LoggerInstance.Warning("PainelMods: " + e.Message); }
            if (DevMode.Value)
                try
                {
                    PBSLoaderCommonInterface.Paineis.Criar(Name, "sinais", "Sinais do rig", "Ctrl+Alt+S")
                        .Texto(Runtime.Rig.Describe)
                        .Texto(Runtime.Rig.PartLines)
                        .Texto(Runtime.Rig.SignalLines);
                }
                catch (Exception e) { LoggerInstance.Warning("painel de sinais: " + e.Message); }
        }
    }

    /// <summary>Um pacote Extra em uso (o ônibus do jogador, nesta etapa).</summary>
    public sealed class PacoteExtra
    {
        public string Id { get; internal set; }
        public string Nome { get; internal set; }
        public string Versao { get; internal set; }
        /// <summary>Pasta do pacote (onde fica o pacote.toml).</summary>
        public string Pasta { get; internal set; }
        /// <summary>Erros e avisos do pacote.toml, já em português, com arquivo e linha.</summary>
        public System.Collections.Generic.IReadOnlyList<string> Problemas { get; internal set; } = Array.Empty<string>();
        /// <summary>Texturas comprimidas (BC7/BC5) aplicadas nos materiais.</summary>
        public int TexturasAplicadas { get; internal set; }
        /// <summary>O jogo abriu o GLB sem imagens do cache (false = GLB completo pelo Piglet, sem compressão).</summary>
        public bool UsandoCache { get; internal set; }
        /// <summary>Materiais trocados pelos do Extra (0 sem o bundle de shaders: ficam os do Piglet).</summary>
        public int MateriaisExtra { get; internal set; }
    }

    /// <summary>Pacotes Extra carregados. API pública do PBSLoaderExtra (em português, como o SDK).</summary>
    public static class Pacotes
    {
        public const string Versao = "0.2.0";

        /// <summary>Pacote do ônibus do jogador, ou null se o ônibus não é Extra.</summary>
        public static PacoteExtra Onibus => Runtime.BusPackage.Public;

        /// <summary>O pacote do ônibus foi aplicado (texturas no lugar) ou recarregado no modo desenvolvedor.</summary>
        public static event Action PacoteAplicado;

        internal static void NotifyApplied()
        {
            foreach (Action d in PacoteAplicado?.GetInvocationList() ?? Array.Empty<Delegate>())
                try { d(); } catch (Exception e) { Sdk.Registrar(e, "Extra.PacoteAplicado"); }
        }
    }
}
