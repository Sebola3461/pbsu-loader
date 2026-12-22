using System;
using HarmonyLib;
using Il2CppMep;
using Il2CppVehiclePhysics;
using MelonLoader;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Veiculos;
using VPVehicleController = Il2Cpp.VPVehicleController;

namespace PBSLoaderCommonFailuresSimulation
{
    internal static class EffectGate
    {
        public static float ThrottleCap = 1f;
        public static bool EngineDisabled;
        public static int? BlockedGear;
        public static int? StuckGear;
        public static (Lado Side, int Number)? LockedDoor;
        public static bool AirConditioningBroken;
        public static bool WipersBroken;

        static bool _forcing;
        static bool _overrideSet;

        public static void Reset()
        {
            ThrottleCap = 1f;
            EngineDisabled = false;
            BlockedGear = null;
            StuckGear = null;
            LockedDoor = null;
            AirConditioningBroken = false;
            WipersBroken = false;
            _overrideSet = false;
        }

        public static bool AnyInputEffect => ThrottleCap < 1f || EngineDisabled || BlockedGear != null || StuckGear != null;

        public static void Force(Action<MEPControlesBus> action)
        {
            var controls = Avancado.Controles;
            if (controls == null) return;
            _forcing = true;
            try { action(controls); }
            catch (Exception e) { MelonLogger.Warning($"[Falhas] comando forçado: {e.Message}"); }
            finally { _forcing = false; }
        }

        public static void ReleaseAutoShiftOverride()
        {
            if (!_overrideSet) return;
            _overrideSet = false;
            try
            {
                if (Avancado.Vpp is { } vpp) vpp.data.Get(Channel.Settings)[SettingsData.AutoShiftOverride] = (int)Gearbox.AutoShiftOverride.None;
            }
            catch (Exception e) { MelonLogger.Warning($"[Falhas] câmbio: {e.Message}"); }
        }

        static bool IsPlayerControls(MEPControlesBus instance) => instance != null && instance.Pointer == Avancado.Controles?.Pointer;

        // Depois da Conducao da Utils e do próprio jogo (Priority.Last): a falha vence tanto o motorista quanto um mod que dirige.
        [HarmonyPatch(typeof(VPVehicleController), "DoUpdateBlocks")]
        static class InputPatch
        {
            [HarmonyPriority(Priority.Last)]
            static void Prefix(VPVehicleController __instance)
            {
                if (Sdk.ModoSeguro || !AnyInputEffect || __instance == null || __instance.Pointer != Avancado.Vpp?.Pointer) return;
                try
                {
                    var input = __instance.data.Get(Channel.Input);
                    if (ThrottleCap < 1f)
                    {
                        int max = (int)(ThrottleCap * 10000f);
                        if (input[InputData.Throttle] > max) input[InputData.Throttle] = max;
                    }
                    if (BlockedGear is int blocked && input[InputData.ManualGear] == blocked) input[InputData.ManualGear] = 0;
                    if (StuckGear is int stuck)
                    {
                        __instance.data.Get(Channel.Settings)[SettingsData.AutoShiftOverride] = (int)Gearbox.AutoShiftOverride.ForceManualShift;
                        _overrideSet = true;
                        input[InputData.AutomaticGear] = (int)Gearbox.AutomaticGear.M;
                        input[InputData.ManualGear] = stuck;
                    }
                    if (EngineDisabled) input[InputData.Key] = -1;
                }
                catch (Exception e) { Sdk.Registrar(e, "Falhas.Entrada"); }
            }
        }

        [HarmonyPatch(typeof(MEPControlesBus), nameof(MEPControlesBus.ClicouLigaDesligaArCondicionado))]
        static class AirConditioningPatch
        {
            static bool Prefix(MEPControlesBus __instance) => Sdk.ModoSeguro || _forcing || !AirConditioningBroken || !IsPlayerControls(__instance);
        }

        [HarmonyPatch(typeof(MEPControlesBus), nameof(MEPControlesBus.ClicouLimpadores))]
        static class WipersPatch
        {
            static bool Prefix(MEPControlesBus __instance) => Sdk.ModoSeguro || !WipersBroken || !IsPlayerControls(__instance);
        }

        [HarmonyPatch(typeof(MEPControlesBus), nameof(MEPControlesBus.ClicouLimpadoresRapidos))]
        static class FastWipersPatch
        {
            static bool Prefix(MEPControlesBus __instance) => Sdk.ModoSeguro || !WipersBroken || !IsPlayerControls(__instance);
        }
    }
}
