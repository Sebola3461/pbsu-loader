using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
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
            FailureFrequency.Off => "off",
            FailureFrequency.Rare => "rare",
            FailureFrequency.Frequent => "frequent",
            _ => "normal",
        });

        public static string PartName(VehiclePart part)
        {
            var wheels = Veiculo.Rodas.Todas;
            var doors = Veiculo.Portas.Todas;
            if (part.Kind == PartKind.Wheel && part.Index < wheels.Count)
                return UiText.Format("failures.detail.wheel", Side(wheels[part.Index].Lado), wheels[part.Index].Eixo + 1);
            if (part.Kind == PartKind.Door && part.Index < doors.Count)
                return UiText.Format("failures.detail.door", doors[part.Index].Numero, Side(doors[part.Index].Lado));
            return SystemName(part.Kind);
        }

        /// <summary>The kind of part, without saying which one.</summary>
        public static string SystemName(PartKind kind) => UiText.Get(PartTextKeys.Name(kind));

        public static string Measure(PartKind kind, PartReading reading) => UiText.Format(PartTextKeys.Measure(kind), reading.Value, reading.Normal);

        public static string StepName(PartKind kind, RepairStep step) => UiText.Get(PartTextKeys.Step(kind, step));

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
