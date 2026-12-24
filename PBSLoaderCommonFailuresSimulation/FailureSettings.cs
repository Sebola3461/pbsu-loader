using System;
using System.Collections.Generic;
using MelonLoader;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonInterface;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonFailuresSimulation
{
    internal sealed class FailureSettings
    {
        internal const string Category = PBSLoaderCommonFailuresSimulationMod.ModName;

        readonly MelonPreferences_Entry<bool> _enabled;
        readonly MelonPreferences_Entry<int> _frequency;
        readonly MelonPreferences_Entry<int> _seed;
        readonly Dictionary<FailureKind, MelonPreferences_Entry<bool>> _kinds = new();

        public FailureSettings()
        {
            MelonPreferences_Category category = MelonPreferences.CreateCategory(Category, UiText.Get("failures.title"));
            _enabled = category.CreateEntry("Enabled", true, UiText.Get("failures.pref.enabled"), UiText.Get("failures.pref.enabled_hint"));
            // Guardada como número porque o menu Mods mostra o nome cru de um enum; a escolha traduzida fica na ficha.
            _frequency = category.CreateEntry("Frequency", (int)FailureFrequency.Normal, UiText.Get("failures.pref.frequency"));
            _seed = category.CreateEntry("Seed", 0, UiText.Get("failures.pref.seed"), UiText.Get("failures.pref.seed_hint"));
            foreach (FailureKind kind in FailureKinds.All)
                _kinds[kind] = category.CreateEntry(kind.ToString(), true, FailureTexts.KindName(kind), $"{FailureTexts.Symptom(kind)} {UiText.Get("failures.pref.kind_hint")}");
            category.SaveToFile(false);
        }

        public event Action? Changed;

        public FailureFrequency Frequency
        {
            get => ClampFrequency(_frequency.Value);
            set
            {
                _frequency.Value = (int)ClampFrequency((int)value);
                MelonPreferences.Save();
                Changed?.Invoke();
            }
        }

        /// <summary>0 draws a new seed every match.</summary>
        public int Seed => _seed.Value;

        public FailureRules Rules
        {
            get
            {
                var allowed = FailureKindMask.None;
                foreach (var kind in _kinds) if (kind.Value.Value) allowed |= kind.Key.ToMask();
                return new FailureRules(_enabled.Value, Frequency, allowed);
            }
        }

        /// <summary>Call after all categories exist.</summary>
        public void RegisterInMenu()
        {
            PainelMods.Nome(Category, UiText.Get("failures.title"));
            PainelMods.Ocultar(Category, _frequency.Identifier);
            _enabled.OnEntryValueChanged.Subscribe((_, _) => Changed?.Invoke());
            foreach (var entry in _kinds.Values) entry.OnEntryValueChanged.Subscribe((_, _) => Changed?.Invoke());
        }

        static FailureFrequency ClampFrequency(int value) =>
            value <= (int)FailureFrequency.Rare ? FailureFrequency.Rare
            : value >= (int)FailureFrequency.Frequent ? FailureFrequency.Frequent
            : FailureFrequency.Normal;
    }
}
