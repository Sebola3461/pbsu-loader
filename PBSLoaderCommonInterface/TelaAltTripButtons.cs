using UnityEngine;
using UnityEngine.UI;

namespace PBSLoaderCommonInterface
{
    // Botões dos mods abaixo da seta do menu lateral (TripButtons).
    internal sealed partial class TelaAlt
    {
        RectTransform _tripButtons;

        void BuildTripButtons()
        {
            _tripButtons = Kit.Novo("BotoesDaPartida", raiz);
            Kit.Ancorar(_tripButtons, new Vector2(0, 1), new Vector2(Margem, -TripButtonLayout.FirstButtonTop), new Vector2(TripButtonLayout.ButtonSize, 0));
            Kit.Coluna(_tripButtons, TripButtonLayout.Gap);
            _tripButtons.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var buttons = new System.Collections.Generic.List<(TripButtons.Entry entry, GameObject go)>();
            foreach (var entry in TripButtons.Entries) buttons.Add((entry, NewTripButton(entry)));
            Sync(() =>
            {
                int visible = 0;
                foreach (var (entry, go) in buttons)
                {
                    bool shown = entry.IsVisible();
                    if (shown) visible++;
                    if (go.activeSelf != shown) go.SetActive(shown);
                }
                TripButtons.VisibleCount = visible;
            });
        }

        GameObject NewTripButton(TripButtons.Entry entry)
        {
            var shortcut = entry.Shortcut;
            var button = Kit.NovoBotao(_tripButtons, null, entry.Icon, Estilo.Icone, shortcut.Executar, TripButtonLayout.ButtonSize);
            string key = shortcut.Combinacao.Vazia ? "" : " (" + shortcut.Combinacao.Legivel() + ")";
            button.visual.dica = Kit.Dica(button.go.GetComponent<RectTransform>(), shortcut.Nome + key, direita: true);
            FadeAtRest(button);
            return button.go;
        }

        static void FadeAtRest(Kit.Botao button)
        {
            var group = button.go.AddComponent<CanvasGroup>();
            Kit.AoQuadro(button.go, () => group.alpha = Mathf.Lerp(0.45f, 1f, button.visual.h));
        }
    }
}
