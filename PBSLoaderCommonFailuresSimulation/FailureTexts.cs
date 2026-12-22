using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils.Veiculos;

namespace PBSLoaderCommonFailuresSimulation
{
    internal static class FailureTexts
    {
        public static string KindName(FailureKind kind) => UiText.Get("failures.kind." + Key(kind));

        public static string Symptom(FailureKind kind) => UiText.Get("failures.symptom." + Key(kind));

        public static string FrequencyName(FailureFrequency frequency) => UiText.Get("failures.frequency." + frequency switch
        {
            FailureFrequency.Rare => "rare",
            FailureFrequency.Frequent => "frequent",
            _ => "normal",
        });

        public static string Detail(ActiveFailure failure)
        {
            switch (failure.Kind)
            {
                case FailureKind.FlatTire:
                    var wheels = Veiculo.Rodas.Todas;
                    if (failure.Detail >= wheels.Count) return "";
                    Roda wheel = wheels[failure.Detail];
                    return UiText.Format("failures.detail.wheel", Side(wheel.Lado), wheel.Eixo + 1);
                case FailureKind.StuckDoor:
                    var doors = Veiculo.Portas.Todas;
                    if (failure.Detail >= doors.Count) return "";
                    Porta door = doors[failure.Detail];
                    return UiText.Format("failures.detail.door", door.Numero, Side(door.Lado));
                case FailureKind.GearFault:
                    return failure.Detail == ActiveFailure.GearStuckInCurrent
                        ? UiText.Get("failures.detail.gear_stuck")
                        : UiText.Format("failures.detail.gear_blocked", failure.Detail);
                case FailureKind.EngineFailure:
                    return failure.Detail == ActiveFailure.EngineFailureFromOverheat ? UiText.Get("failures.detail.engine_seized") : "";
                default:
                    return "";
            }
        }

        static string Side(Lado side) => UiText.Get(side == Lado.Esquerdo ? "failures.side.left" : "failures.side.right");

        static string Key(FailureKind kind) => kind switch
        {
            FailureKind.Overheat => "overheat",
            FailureKind.FlatTire => "flat_tire",
            FailureKind.EngineFailure => "engine",
            FailureKind.AirLeak => "air_leak",
            FailureKind.StuckDoor => "stuck_door",
            FailureKind.GearFault => "gear",
            FailureKind.AirConditioning => "air_conditioning",
            _ => "wipers",
        };
    }
}
