using System;
using UnityEngine;

namespace PBSLoaderCommonInterface.Localization
{
    // Mantém o idioma do próprio jogo (MepPrefs "idioma") de acordo com a escolha do jogador. A troca usa os
    // botões nativos do menu (MEPCanvasStart.TraduzPortugues/TraduzIngles): eles gravam a preferência, salvam a
    // configuração e recarregam a cena 0, e as telas redesenhadas se remontam já no idioma novo.
    internal static class NativeLanguage
    {
        internal const string PortugueseButton = "/botaoPortugues";
        internal const string EnglishButton = "/botaoEnglish";
        const string PreferenceKey = "idioma";

        static bool _checkedThisSession;

        internal static string CurrentTag()
        {
            try { return Il2Cpp.MepPrefs.hasInitialized ? Il2Cpp.MepPrefs.GetString(PreferenceKey, "") ?? "" : ""; }
            catch (Exception) { return ""; }
        }

        internal static string ButtonFor(UiLanguage language) =>
            UiLanguageCodes.ToNativeTag(language) == "en-US" ? EnglishButton : PortugueseButton;

        // Aplica a escolha ao jogo. "botao" acha o controle nativo pelo caminho dentro do menu.
        internal static void Apply(UiLanguage language, Func<string, Transform> botao)
        {
            var b = botao(ButtonFor(language));
            if (b == null)
            {
                MelonLoader.Melon<PBSLoaderCommonInterfaceMod>.Logger.Warning("Botão de idioma do jogo não encontrado: " + ButtonFor(language));
                return;
            }
            Orig.Clicar(b);
        }

        // Uma vez por sessão: se o jogo estiver num idioma diferente do escolhido (preferências do jogo apagadas,
        // ou a escolha feita antes desta versão), corrige. A conferência única evita recarregar a cena em loop.
        internal static void ReconcileOnce(Func<string, Transform> botao)
        {
            if (_checkedThisSession || !UiText.HasChoice) return;
            var native = CurrentTag();
            if (native.Length == 0) return;
            _checkedThisSession = true;
            if (native != UiLanguageCodes.ToNativeTag(UiText.Current)) Apply(UiText.Current, botao);
        }
    }
}
