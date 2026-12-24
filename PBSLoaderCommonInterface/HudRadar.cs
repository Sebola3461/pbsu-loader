using MelonLoader;
using PBSLoaderCommonInterface.MapView;
using PBSLoaderCommonUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonInterface
{
    // Moldura moderna para o Radar / GPS e espelhos virtuais do jogo (Canvas / Canvas Atualizado).
    // Esconde os RawImages crus do jogo via CanvasGroup (sem desativar as câmeras RenderTexture) e
    // desenha quadros alinhados que desviam automaticamente das sidebars quando abertas.
    internal static class HudRadar
    {
        internal static MelonPreferences_Entry<bool> PrefRadar;
        internal static MelonPreferences_Entry<bool> PrefEspelhos;

        internal static void CriarPreferencias(MelonPreferences_Category cat)
        {
            PrefRadar = cat.CreateEntry("RadarEstilizado", true, UiText.Get("prefs.styled_radar"),
                UiText.Get("prefs.styled_radar_hint"));
            PrefEspelhos = cat.CreateEntry("EspelhosEstilizados", true, UiText.Get("prefs.styled_mirrors"),
                UiText.Get("prefs.styled_mirrors_hint"));
        }

        const float RadarLado = 236f, RadarTopo = 26f, EspelhoLarg = 216f, EspelhoAlt = 312f;

        static GameObject _canvas;
        static RectTransform _radarRaiz, _espEsqRaiz, _espDirRaiz;
        static RawImage _radarImg, _espEsqImg, _espDirImg;
        static Text _mapHint;
        static Image _radarBackground;
        static RawImage _origGps, _origEsq, _origDir;
        static CanvasGroup _cgGps, _cgEsq, _cgDir;
        static float _proxBusca;
        static float _xRadar, _xEsq, _xDir;

        internal static bool GpsVisivel => _origGps != null && !_origGps.WasCollected
            && _origGps.gameObject.activeInHierarchy && _origGps.enabled && _origGps.texture != null;

        internal static void AlternarGps()
        {
            var extras = Orig.Raiz("Canvas", "botoesControlesExtras")?.Find("botoesControlesExtras");
            if (extras == null) return;
            for (int i = 0; i < extras.childCount; i++)
            {
                var f = extras.GetChild(i);
                var img = f.GetComponent<Image>();
                if (f.GetComponent<Button>() != null && img != null && img.sprite != null && img.sprite.name == "GPS")
                {
                    Orig.Clicar(f);
                    return;
                }
            }
        }

        static void Construir()
        {
            if (_canvas != null && !_canvas.WasCollected) return;
            Theme.Carregar();
            _canvas = new GameObject("PBSLoaderCommonInterface_Radar") { layer = 5 };
            Object.DontDestroyOnLoad(_canvas);
            var cv = _canvas.AddComponent<Canvas>();
            cv.renderMode = RenderMode.ScreenSpaceOverlay;
            cv.sortingOrder = 290; // abaixo dos avisos/painel (300) e sidebars (500), acima da HUD do jogo (0)
            var sc = _canvas.AddComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920, 1080);
            sc.matchWidthOrHeight = 0.5f;
            _canvas.AddComponent<GraphicRaycaster>();

            // --- Radar / GPS (canto inferior esquerdo) ---
            _radarRaiz = Kit.Novo("RadarCard", _canvas.transform);
            Kit.Ancorar(_radarRaiz, new Vector2(0, 0), new Vector2(24, 24), new Vector2(RadarLado, RadarLado + RadarTopo));
            _radarBackground = Kit.Fundo(_radarRaiz, Theme.Solido, Theme.Alfa(Theme.Painel, 0.88f));
            Kit.Contorno(_radarRaiz, Theme.LinhaForte);
            var col = Kit.Coluna(_radarRaiz, 0);
            Kit.Pad(col, 2, 2, 2, 2);

            var cab = Kit.Novo("Cabecalho", _radarRaiz);
            Kit.Fundo(cab, Theme.Solido, Theme.Alfa(Theme.Cartao, 0.92f)).raycastTarget = false;
            Kit.Marca(cab, Theme.Acento, 3f).raycastTarget = false;
            var hl = Kit.Linha(cab, 6, 0, TextAnchor.MiddleLeft);
            Kit.Pad(hl, 10, 8, 0, 0);
            Kit.Tam(cab, -1, RadarTopo);
            var tit = Kit.Texto(cab, "RADAR", 11, Theme.Texto, true);
            tit.horizontalOverflow = HorizontalWrapMode.Overflow;
            Kit.Tam(tit, -1, 18, 1);
            _mapHint = Kit.Texto(cab, "", 11, Theme.TextoDim, true, TextAnchor.MiddleRight);
            _mapHint.horizontalOverflow = HorizontalWrapMode.Overflow;
            Kit.Tam(_mapHint, 150, 18);

            var visor = Kit.Novo("Visor", _radarRaiz);
            Kit.Tam(visor, -1, -1, 1, 1);
            visor.gameObject.AddComponent<RectMask2D>();
            _radarImg = Kit.Encher(Kit.Novo("Img", visor)).gameObject.AddComponent<RawImage>();
            _radarImg.raycastTarget = false;
            MakeRadarOpenMap();

            // --- Espelhos virtuais (esquerdo e direito no alto) ---
            (_espEsqRaiz, _espEsqImg) = CriarEspelho("EspelhoEsq", true);
            (_espDirRaiz, _espDirImg) = CriarEspelho("EspelhoDir", false);

            _radarRaiz.gameObject.SetActive(false);
            _espEsqRaiz.gameObject.SetActive(false);
            _espDirRaiz.gameObject.SetActive(false);
            _xRadar = 24f;
            _xEsq = 24f;
            _xDir = -24f;
        }

        static void MakeRadarOpenMap()
        {
            var button = _radarRaiz.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener((UnityAction)(System.Action)OpenMap);
        }

        static void OpenMap()
        {
            if (Atalhos.Digitando()) return;
            // Selecionado, o minimapa abriria o mapa de novo com Espaço ou Enter, que são teclas de direção.
            EventSystem.current?.SetSelectedGameObject(null);
            MapScreen.MapScreen.Open();
        }

        static void UpdateMapHint()
        {
            MapImageState state = MapScreen.MapSession.State;
            if (_radarBackground.raycastTarget != (state != MapImageState.Unavailable)) _radarBackground.raycastTarget = !_radarBackground.raycastTarget;
            string text = MapHintText(state);
            if (_mapHint.text != text) _mapHint.text = text;
        }

        static string MapHintText(MapImageState state)
        {
            if (state == MapImageState.Unavailable) return "";
            if (state == MapImageState.Drawing) return UiText.Get("map.drawing");
            string key = MapScreen.MapScreen.ShortcutLabel;
            return key.Length > 0 ? UiText.Format("map.expand_key", key) : UiText.Get("map.expand_click");
        }

        static (RectTransform rt, RawImage img) CriarEspelho(string nome, bool esquerdo)
        {
            var rt = Kit.Novo(nome, _canvas.transform);
            Kit.Ancorar(rt, new Vector2(esquerdo ? 0 : 1, 1),
                new Vector2(esquerdo ? 24 : -24, -TripButtons.ContentTop),
                new Vector2(EspelhoLarg, EspelhoAlt + 22));
            Kit.Fundo(rt, Theme.Solido, Theme.Alfa(Theme.Painel, 0.86f)).raycastTarget = false;
            Kit.Contorno(rt, Theme.LinhaForte);
            var col = Kit.Coluna(rt, 0);
            Kit.Pad(col, 2, 2, 2, 2);

            var cab = Kit.Novo("Cab", rt);
            Kit.Fundo(cab, Theme.Solido, Theme.Alfa(Theme.Cartao, 0.92f)).raycastTarget = false;
            Kit.Marca(cab, Theme.LinhaForte, 3f).raycastTarget = false;
            var hl = Kit.Linha(cab, 4, 0, esquerdo ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);
            Kit.Pad(hl, 8, 8, 0, 0);
            Kit.Tam(cab, -1, 20);
            var lbl = Kit.Texto(cab, esquerdo ? UiText.Get("hud.left_mirror") : UiText.Get("hud.right_mirror"), 10, Theme.TextoDim, true,
                esquerdo ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);
            lbl.horizontalOverflow = HorizontalWrapMode.Overflow;
            Kit.Tam(lbl, -1, 16, 1);

            var visor = Kit.Novo("Visor", rt);
            Kit.Tam(visor, -1, -1, 1, 1);
            visor.gameObject.AddComponent<RectMask2D>();
            var img = Kit.Encher(Kit.Novo("Img", visor)).gameObject.AddComponent<RawImage>();
            img.raycastTarget = false;
            return (rt, img);
        }

        static void BuscarOriginais()
        {
            if (Time.unscaledTime < _proxBusca) return;
            _proxBusca = Time.unscaledTime + 1f;

            var atual = Orig.Raiz("Canvas", "Canvas Atualizado")?.Find("Canvas Atualizado");
            if (atual == null) return;

            if (_origGps == null || _origGps.WasCollected)
            {
                _origGps = atual.Find("gps")?.GetComponent<RawImage>();
                _cgGps = GarantirCg(_origGps);
            }
            if (_origEsq == null || _origEsq.WasCollected)
            {
                _origEsq = atual.Find("espelho virtual 1")?.GetComponent<RawImage>();
                _cgEsq = GarantirCg(_origEsq);
            }
            if (_origDir == null || _origDir.WasCollected)
            {
                _origDir = atual.Find("espelho virtual 2")?.GetComponent<RawImage>();
                _cgDir = GarantirCg(_origDir);
            }
        }

        static CanvasGroup GarantirCg(RawImage img)
        {
            if (img == null) return null;
            var cg = img.GetComponent<CanvasGroup>();
            if (cg == null) cg = img.gameObject.AddComponent<CanvasGroup>();
            return cg;
        }

        static void SetOriginalVisivel(CanvasGroup cg, bool visivelOriginal)
        {
            if (cg == null || cg.WasCollected) return;
            float a = visivelOriginal ? 1f : 0f;
            if (Mathf.Abs(cg.alpha - a) > 0.01f) cg.alpha = a;
            if (cg.blocksRaycasts != visivelOriginal) cg.blocksRaycasts = visivelOriginal;
        }

        internal static void Atualizar(bool mostrar)
        {
            if (!Veiculo.Existe)
            {
                SetOriginalVisivel(_cgGps, true);
                SetOriginalVisivel(_cgEsq, true);
                SetOriginalVisivel(_cgDir, true);
                if (_canvas != null && !_canvas.WasCollected && _canvas.activeSelf) _canvas.SetActive(false);
                return;
            }

            if (_origGps == null || _origGps.WasCollected || _origEsq == null || _origEsq.WasCollected)
                BuscarOriginais();

            bool usaRadar = mostrar && (PrefRadar == null || PrefRadar.Value) && GpsVisivel;
            bool usaEsq = mostrar && (PrefEspelhos == null || PrefEspelhos.Value) && Ativo(_origEsq);
            bool usaDir = mostrar && (PrefEspelhos == null || PrefEspelhos.Value) && Ativo(_origDir);

            SetOriginalVisivel(_cgGps, !usaRadar);
            SetOriginalVisivel(_cgEsq, !usaEsq);
            SetOriginalVisivel(_cgDir, !usaDir);

            if (!usaRadar && !usaEsq && !usaDir)
            {
                if (_canvas != null && !_canvas.WasCollected && _canvas.activeSelf) _canvas.SetActive(false);
                return;
            }

            Construir();
            if (!_canvas.activeSelf) _canvas.SetActive(true);

            float dt = Mathf.Min(1f, Time.unscaledDeltaTime * 12f);
            float margem = HudAvisos.Margem?.Value ?? 24f;

            if (_radarRaiz.gameObject.activeSelf != usaRadar) _radarRaiz.gameObject.SetActive(usaRadar);
            if (usaRadar)
            {
                if (_radarImg.texture != _origGps.texture) _radarImg.texture = _origGps.texture;
                if (_radarImg.uvRect != _origGps.uvRect) _radarImg.uvRect = _origGps.uvRect;
                float alvoX = 24f + TelaAlt.LarguraEsquerdaOcupada;
                _xRadar = Mathf.Lerp(_xRadar, alvoX, dt);
                _radarRaiz.anchoredPosition = new Vector2(_xRadar, margem);
                UpdateMapHint();
            }

            if (_espEsqRaiz.gameObject.activeSelf != usaEsq) _espEsqRaiz.gameObject.SetActive(usaEsq);
            if (usaEsq)
            {
                if (_espEsqImg.texture != _origEsq.texture) _espEsqImg.texture = _origEsq.texture;
                if (_espEsqImg.uvRect != _origEsq.uvRect) _espEsqImg.uvRect = _origEsq.uvRect;
                float alvoX = 24f + TelaAlt.LarguraEsquerdaOcupada;
                _xEsq = Mathf.Lerp(_xEsq, alvoX, dt);
                _espEsqRaiz.anchoredPosition = new Vector2(_xEsq, -TripButtons.ContentTop);
            }

            if (_espDirRaiz.gameObject.activeSelf != usaDir) _espDirRaiz.gameObject.SetActive(usaDir);
            if (usaDir)
            {
                if (_espDirImg.texture != _origDir.texture) _espDirImg.texture = _origDir.texture;
                if (_espDirImg.uvRect != _origDir.uvRect) _espDirImg.uvRect = _origDir.uvRect;
                float alvoX = -24f - TelaAlt.LarguraOcupada;
                _xDir = Mathf.Lerp(_xDir, alvoX, dt);
                _espDirRaiz.anchoredPosition = new Vector2(_xDir, -TripButtons.ContentTop);
            }
        }

        static bool Ativo(RawImage r) =>
            r != null && !r.WasCollected && r.gameObject.activeInHierarchy && r.enabled && r.texture != null;
    }
}
