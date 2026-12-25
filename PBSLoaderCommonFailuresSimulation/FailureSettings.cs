using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonInterface;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils.Partida;

namespace PBSLoaderCommonFailuresSimulation
{
    internal sealed class FailureSettings
    {
        internal const string Category = PBSLoaderCommonFailuresSimulationMod.ModName;

        readonly MelonPreferences_Entry<int> _frequency;
        readonly MelonPreferences_Entry<int> _seed;
        readonly MelonPreferences_Entry<bool> _acceptsMechanic;
        readonly Dictionary<FailureKind, MelonPreferences_Entry<bool>> _kinds = new();

        public FailureSettings()
        {
            MelonPreferences_Category category = MelonPreferences.CreateCategory(Category, UiText.Get("failures.title"));
            _frequency = category.CreateEntry("TripFrequency", (int)FailureFrequency.Off, UiText.Get("failures.pref.frequency"));
            _seed = category.CreateEntry("Seed", 0, UiText.Get("failures.pref.seed"), UiText.Get("failures.pref.seed_hint"));
            _acceptsMechanic = category.CreateEntry("AcceptsMechanic", false, UiText.Get("failures.pref.accepts_mechanic"), UiText.Get("failures.pref.accepts_mechanic_hint"));
            foreach (FailureKind kind in FailureKinds.All)
                _kinds[kind] = category.CreateEntry(kind.ToString(), true, FailureTexts.KindName(kind), $"{FailureTexts.Symptom(kind)} {UiText.Get("failures.pref.kind_hint")}");
            category.SaveToFile(false);
        }

        public event Action? Changed;

        /// <summary>What the player chose for the trip, on the line screen.</summary>
        public FailureFrequency Frequency
        {
            get => (FailureFrequency)Math.Clamp(_frequency.Value, (int)FailureFrequency.Off, (int)FailureFrequency.Frequent);
            set
            {
                _frequency.Value = (int)value;
                MelonPreferences.Save();
                Changed?.Invoke();
            }
        }

        /// <summary>0 draws a new seed every match.</summary>
        public int Seed => _seed.Value;

        /// <summary>Other players may repair this bus.</summary>
        public bool AcceptsMechanic => _acceptsMechanic.Value;

        public MelonPreferences_Entry AcceptsMechanicEntry => _acceptsMechanic;

        /// <summary>The session rules, when there are any, take the place of the choices of the player (D5).</summary>
        public FailureRules Rules
        {
            get
            {
                if (BusWorkshop.SessionRules is { } session)
                    return new FailureRules(session.Enabled, (FailureFrequency)Math.Min(session.Frequency, (byte)FailureFrequency.Frequent), (FailureKindMask)session.Allowed & FailureKindMask.All);
                return new FailureRules(Frequency != FailureFrequency.Off, Frequency, Allowed);
            }
        }

        public FailureKindMask Allowed
        {
            get
            {
                var allowed = FailureKindMask.None;
                foreach (var kind in _kinds) if (kind.Value.Value) allowed |= kind.Key.ToMask();
                return allowed;
            }
        }

        /// <summary>Call after all categories exist.</summary>
        public void RegisterInMenu()
        {
            PainelMods.Nome(Category, UiText.Get("failures.title"));
            PainelMods.Ocultar(Category, _frequency.Identifier);
            BusWorkshop.SessionRulesChanged += () => Changed?.Invoke();
            foreach (var entry in _kinds.Values) entry.OnEntryValueChanged.Subscribe((_, _) => Changed?.Invoke());
            AddTripChoice();
        }

        void AddTripChoice() => Selecao.TripChoices(Category)
            .Secao(UiText.Get("failures.title"))
            .Abas(() => (int)Frequency, i => Frequency = (FailureFrequency)i,
                Enum.GetValues<FailureFrequency>().Select(f => (Func<string>)(() => FailureTexts.FrequencyName(f))).ToArray())
            .Texto(() => UiText.Get(Frequency == FailureFrequency.Off ? "failures.trip.off_note" : "failures.trip.on_note"));
    }
}
