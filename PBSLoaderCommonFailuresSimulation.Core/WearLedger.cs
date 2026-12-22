using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>Km since the last service of each system of one bus. Saved between matches; active failures are not.</summary>
    public sealed class WearLedger
    {
        readonly Dictionary<FailureKind, double> _km = new();

        public double KmSinceService(FailureKind kind) => _km.TryGetValue(kind, out double km) ? km : 0;

        public void AddKm(double km)
        {
            if (!(km > 0) || double.IsInfinity(km)) return;
            foreach (FailureKind kind in FailureKinds.All) _km[kind] = KmSinceService(kind) + km;
        }

        public void Reset(FailureKind kind) => _km[kind] = 0;

        /// <summary>
        /// Hazard multiplier: 1 when fresh, 2 at <see cref="FailureTuning.WearDoublingKm"/>, up to
        /// <see cref="FailureTuning.MaxWearMultiplier"/>: an old bus fails more, never one failure after another.
        /// </summary>
        public double HazardMultiplier(FailureKind kind, FailureTuning tuning) =>
            Math.Min(Math.Max(1, tuning.MaxWearMultiplier), 1 + KmSinceService(kind) / Math.Max(1, tuning.WearDoublingKm));

        internal IReadOnlyDictionary<FailureKind, double> Snapshot() => _km;

        internal void Set(FailureKind kind, double km)
        {
            if (km >= 0 && !double.IsNaN(km) && !double.IsInfinity(km)) _km[kind] = km;
        }
    }

    /// <summary>Wear of every bus the player drove, by vehicle id, as JSON. A damaged file starts over instead of failing.</summary>
    public sealed class WearStore
    {
        const int FormatVersion = 1;
        /// <summary>The file is user data: cap what one load can grow.</summary>
        const int MaxVehicles = 2000;

        readonly Dictionary<string, WearLedger> _vehicles = new(StringComparer.Ordinal);

        public int Count => _vehicles.Count;

        public WearLedger For(string vehicleId)
        {
            if (!_vehicles.TryGetValue(vehicleId, out WearLedger? ledger)) _vehicles[vehicleId] = ledger = new WearLedger();
            return ledger;
        }

        public string ToJson()
        {
            var file = new WearFile
            {
                Version = FormatVersion,
                Vehicles = _vehicles.ToDictionary(
                    v => v.Key,
                    v => v.Value.Snapshot().ToDictionary(k => k.Key.ToString(), k => Math.Round(k.Value, 3))),
            };
            return JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true });
        }

        /// <summary>Reads a saved store; null or damaged text gives an empty store and <paramref name="damaged"/> true.</summary>
        public static WearStore FromJson(string? json, out bool damaged)
        {
            var store = new WearStore();
            damaged = false;
            if (string.IsNullOrWhiteSpace(json)) return store;
            try
            {
                WearFile? file = JsonSerializer.Deserialize<WearFile>(json);
                if (file?.Vehicles == null || file.Version != FormatVersion)
                {
                    damaged = true;
                    return store;
                }
                foreach (var vehicle in file.Vehicles.Take(MaxVehicles))
                {
                    if (string.IsNullOrWhiteSpace(vehicle.Key) || vehicle.Value == null) continue;
                    WearLedger ledger = store.For(vehicle.Key);
                    foreach (var entry in vehicle.Value)
                        if (Enum.TryParse(entry.Key, out FailureKind kind) && Enum.IsDefined(typeof(FailureKind), kind)) ledger.Set(kind, entry.Value);
                }
            }
            catch (JsonException)
            {
                damaged = true;
                return new WearStore();
            }
            return store;
        }

        sealed class WearFile
        {
            [JsonPropertyName("version")] public int Version { get; set; }
            [JsonPropertyName("vehicles")] public Dictionary<string, Dictionary<string, double>>? Vehicles { get; set; }
        }
    }
}
