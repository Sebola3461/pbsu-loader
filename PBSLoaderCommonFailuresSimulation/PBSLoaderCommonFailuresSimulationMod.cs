using System;
using System.Linq;
using MelonLoader;
using PBSLoaderCommonUtils;

[assembly: MelonInfo(typeof(PBSLoaderCommonFailuresSimulation.PBSLoaderCommonFailuresSimulationMod), "PBSLoaderCommonFailuresSimulation", "0.1.0", "nzrn")]
[assembly: MelonGame(null, "Proton Bus Simulator")]
[assembly: MelonAdditionalDependencies("PBSLoaderCommonUtils", "PBSLoaderCommonInterface")]

namespace PBSLoaderCommonFailuresSimulation
{
    public sealed class PBSLoaderCommonFailuresSimulationMod : MelonMod
    {
        internal const string ModName = "PBSLoaderCommonFailuresSimulation";
        const string TestFlag = "--pbsloadercommonfailuressimulation-teste";
        const string InterfaceName = "PBSLoaderCommonInterface";
        const string MinimumUtils = "2.7.1";
        static readonly Version MinimumInterface = new(0, 19, 0);

        FailureSettings? _settings;
        FailureSession? _session;
        FailureSheet? _sheet;

        public override void OnInitializeMelon()
        {
            if (!Sdk.Requer(MinimumUtils, ModName) || !InterfaceIsRecentEnough()) return;
            _settings = new FailureSettings();
            _session = new FailureSession(_settings);
        }

        public override void OnLateInitializeMelon()
        {
            if (_settings == null || _session == null) return;
            _settings.RegisterInMenu();
            bool testButtons = Environment.GetCommandLineArgs().Contains(TestFlag, StringComparer.OrdinalIgnoreCase);
            _sheet = new FailureSheet(_session, _settings, testButtons);
            FailureSelfTest.StartIfRequested(_session);
        }

        public override void OnDeinitializeMelon()
        {
            _sheet?.Dispose();
            _session?.Dispose();
            _sheet = null;
            _session = null;
        }

        bool InterfaceIsRecentEnough()
        {
            MelonBase? ui = MelonBase.RegisteredMelons.FirstOrDefault(m => m.Info.Name == InterfaceName);
            if (ui != null && Version.TryParse(ui.Info.Version, out Version? version) && version >= MinimumInterface) return true;
            LoggerInstance.Error($"As falhas precisam do {InterfaceName} {MinimumInterface} ou mais novo (encontrado: {ui?.Info.Version ?? "nenhum"}). Atualize o loader.");
            return false;
        }
    }
}
