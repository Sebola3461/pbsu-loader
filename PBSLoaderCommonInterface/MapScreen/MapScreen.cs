using System;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonInterface.MapView;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PBSLoaderCommonInterface.MapScreen
{
    /// <summary>Mapa de tela inteira da viagem, com zoom, arraste e a posição do ônibus. O jogo continua rodando por baixo.</summary>
    internal static class MapScreen
    {
        const string InputOwner = "MapaTelaCheia";
        const float HeaderHeight = 72f, WheelZoom = 1.2f, ButtonZoom = 1.6f, KeyPanPerSecond = 900f;
        const float ArrowSize = 34f, ArrowOutlineSize = 46f;

        static Atalho _shortcut;
        static GameObject _canvas;
        static RectTransform _area, _tilesLayer, _busMarker, _controls;
        static Text _message;
        static MapTileSet _shownTiles;
        static MapViewport _viewport;
        static Texture2D _arrow;
        static int _tilesPlaced, _toggledAtFrame = -1, _openedAtFrame = -1;
        static bool _following, _dragging;
        static Vector2 _lastMouse;

        internal static bool IsOpen => _canvas != null && !_canvas.WasCollected;

        /// <summary>Tecla atual do mapa, para mostrar ao jogador; vazia quando ele tirou o atalho.</summary>
        internal static string ShortcutLabel => _shortcut == null || _shortcut.Combinacao.Vazia ? "" : _shortcut.Combinacao.Legivel();

        internal static void RegisterShortcut() =>
            _shortcut = Atalhos.Registrar("PBSLoaderCommonInterface", "MapaTelaCheia", UiText.Get("shortcuts.full_map"), "F3", Toggle,
                UiText.Get("shortcuts.full_map_hint"));

        internal static void Toggle()
        {
            if (_toggledAtFrame == Time.frameCount) return;
            if (IsOpen) Close();
            else Open();
        }

        internal static void Open()
        {
            if (IsOpen || !CanBeOpen() || Atalhos.Digitando()) return;
            _toggledAtFrame = _openedAtFrame = Time.frameCount;
            Build();
        }

        internal static void Close()
        {
            if (!IsOpen) return;
            _toggledAtFrame = Time.frameCount;
            UnityEngine.Object.Destroy(_canvas);
            _canvas = null;
            _dragging = false;
            Teclado.BloquearTeclasDiretas(InputOwner, false);
            Mouse.Soltar(InputOwner, false);
        }

        internal static void Update()
        {
            if (!IsOpen) return;
            if (!CanBeOpen())
            {
                Close();
                return;
            }
            Mouse.Soltar(InputOwner);
            Teclado.BloquearTeclasDiretas(InputOwner);
            if (_toggledAtFrame != Time.frameCount && ClosePressed())
            {
                Close();
                return;
            }
            // O CanvasScaler só aplica a escala da tela no próprio Update; antes disso a área do mapa tem outro tamanho.
            if (Time.frameCount <= _openedAtFrame + 1) return;
            ShowTiles();
            if (_viewport == null) return;
            _viewport.Resize(_area.rect.width, _area.rect.height);
            HandleKeys();
            HandleMouse();
            PlaceMap();
        }

        internal static void ShowWholeMap()
        {
            _following = false;
            _viewport?.Fit();
        }

        internal static void ShowBus()
        {
            if (_viewport == null || !Veiculo.Existe) return;
            _following = true;
            Vector3 bus = MapSession.ToMap(Veiculo.Raiz.position);
            _viewport.ShowStreetsAt(bus.x, bus.z);
        }

        static bool CanBeOpen() => Sdk.Fase == Fase.Dirigindo && !Telas.AlgumaAberta && !TelaMods.Aberta;

        static bool ClosePressed() => Teclado.TeclaDesceu(KeyCode.Escape) || (_shortcut != null && Pressed(_shortcut.Combinacao));

        static bool Pressed(Combinacao keys) =>
            !keys.Vazia && Teclado.TeclaDesceu(keys.Tecla) && (keys.SoModificador
                || (keys.Ctrl == Held(KeyCode.LeftControl, KeyCode.RightControl)
                    && keys.Alt == Held(KeyCode.LeftAlt, KeyCode.RightAlt)
                    && keys.Shift == Held(KeyCode.LeftShift, KeyCode.RightShift)));

        static bool Held(KeyCode left, KeyCode right) => Teclado.TeclaSegurada(left) || Teclado.TeclaSegurada(right);

        static void HandleKeys()
        {
            float step = KeyPanPerSecond * Time.unscaledDeltaTime;
            // Pan arrasta o mapa: para ver o que está ao norte, ele desce.
            float x = Axis(KeyCode.LeftArrow, KeyCode.RightArrow), y = Axis(KeyCode.DownArrow, KeyCode.UpArrow);
            if (x != 0f || y != 0f) Pan(x * step, y * step);
            if (Teclado.TeclaDesceu(KeyCode.C)) ShowBus();
            if (Teclado.TeclaDesceu(KeyCode.KeypadPlus) || Teclado.TeclaDesceu(KeyCode.Equals)) ZoomByButton(ButtonZoom);
            if (Teclado.TeclaDesceu(KeyCode.KeypadMinus) || Teclado.TeclaDesceu(KeyCode.Minus)) ZoomByButton(1f / ButtonZoom);
        }

        static float Axis(KeyCode positive, KeyCode negative) =>
            (Teclado.TeclaSegurada(positive) ? 1f : 0f) - (Teclado.TeclaSegurada(negative) ? 1f : 0f);

        static void HandleMouse()
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, Input.mousePosition, null, out Vector2 mouse);
            bool overMap = _area.rect.Contains(mouse) && !RectTransformUtility.RectangleContainsScreenPoint(_controls, Input.mousePosition, null);
            float wheel = Input.mouseScrollDelta.y;
            if (overMap && wheel != 0f) _viewport.ZoomBy(Mathf.Pow(WheelZoom, wheel), mouse.x, mouse.y);

            if (Input.GetMouseButtonDown(0)) _dragging = overMap;
            else if (!Input.GetMouseButton(0)) _dragging = false;
            else if (_dragging && mouse != _lastMouse) Pan(mouse.x - _lastMouse.x, mouse.y - _lastMouse.y);
            _lastMouse = mouse;
        }

        static void Pan(float x, float y)
        {
            _following = false;
            _viewport.Pan(x, y);
        }

        static void ZoomByButton(float factor) => _viewport?.ZoomBy(factor, 0f, 0f);

        static void ShowTiles()
        {
            MapTileSet tiles = MapSession.Tiles;
            string message = tiles != null ? "" : MapSession.State == MapImageState.Drawing ? UiText.Get("map.drawing") : UiText.Get("map.unavailable");
            if (_message.text != message) _message.text = message;
            if (_shownTiles != tiles)
            {
                _shownTiles = tiles;
                _viewport = tiles == null ? null : new MapViewport(tiles.Bounds, tiles.MetresPerPixel);
                _following = false;
            }
            if (tiles == null) return;
            while (_tilesPlaced < MapSession.Textures.Count) PlaceTile(tiles.Tiles[_tilesPlaced], MapSession.Textures[_tilesPlaced++]);
        }

        static void PlaceTile(MapTile tile, Texture2D texture)
        {
            RectTransform rt = Kit.Ancorar(Kit.Novo("Quadrado", _tilesLayer), Vector2.zero,
                new Vector2(tile.Column, tile.Row) * MapTileSet.TileSide, Vector2.one * MapTileSet.TileSide);
            var image = rt.gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
        }

        static void PlaceMap()
        {
            bool hasBus = Veiculo.Existe;
            if (_busMarker.gameObject.activeSelf != hasBus) _busMarker.gameObject.SetActive(hasBus);
            if (hasBus)
            {
                Vector3 bus = MapSession.ToMap(Veiculo.Raiz.position), forward = Veiculo.Raiz.forward;
                if (_following) _viewport.CenterOn(bus.x, bus.z);
                (float x, float y) = _viewport.ToView(bus.x, bus.z);
                _busMarker.anchoredPosition = new Vector2(x, y);
                _busMarker.localEulerAngles = new Vector3(0f, 0f, -Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg);
            }
            (float left, float bottom) = _viewport.ToView(_shownTiles.Bounds.MinX, _shownTiles.Bounds.MinZ);
            _tilesLayer.anchoredPosition = new Vector2(left, bottom);
            _tilesLayer.localScale = Vector3.one * (_viewport.Scale * _shownTiles.MetresPerPixel);
        }

        static void Build()
        {
            Theme.Carregar();
            _tilesPlaced = 0;
            _canvas = new GameObject("PBSLoaderCommonInterface_Mapa") { layer = 5 };
            UnityEngine.Object.DontDestroyOnLoad(_canvas);
            var canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 870; // acima dos painéis (850), abaixo das telas dos mods (880)
            var scaler = _canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            _canvas.AddComponent<GraphicRaycaster>();

            RectTransform root = Kit.Encher(Kit.Novo("Raiz", _canvas.transform));
            Kit.Fundo(root, null, Theme.PaginaFundo);
            BuildMapArea(root);
            Kit.Cabecalho(root, MapSession.MapName, null, out Text subtitle, out RectTransform actions);
            subtitle.gameObject.SetActive(false);
            Kit.NovoBotao(actions, UiText.Get("common.close"), Ico.Fechar, Estilo.Secundario, Close);
            BuildControls(root);
            string closeKeys = ShortcutLabel.Length > 0 ? ShortcutLabel + " / Esc" : "Esc";
            Kit.Rodape(root, () => UiText.Format("map.footer", closeKeys));
            Anim.EntrarTela(root, 0f, 0.16f);
        }

        static void BuildMapArea(RectTransform root)
        {
            _area = Kit.Encher(Kit.Novo("Mapa", root));
            _area.offsetMin = new Vector2(0f, Kit.AlturaRodape);
            _area.offsetMax = new Vector2(0f, -HeaderHeight);
            (byte r, byte g, byte b) = MapImageBuilder.Background;
            Kit.Fundo(_area, null, new Color32(r, g, b, 255));
            _area.gameObject.AddComponent<RectMask2D>();

            _tilesLayer = Kit.Novo("Quadrados", _area);
            Kit.Ancorar(_tilesLayer, Vector2.one * 0.5f, Vector2.zero, Vector2.zero);
            _busMarker = Kit.Ancorar(Kit.Novo("MeuOnibus", _area), Vector2.one * 0.5f, Vector2.zero, Vector2.zero);
            AddArrow(ArrowOutlineSize, Color.white);
            AddArrow(ArrowSize, Theme.Acento);
            _busMarker.gameObject.SetActive(false);

            _message = Kit.Texto(_area, "", 18, Theme.TextoDim, true, TextAnchor.MiddleCenter);
            Kit.Encher(_message.rectTransform);
            _message.raycastTarget = false;
        }

        static void AddArrow(float size, Color color)
        {
            var image = Kit.Ancorar(Kit.Novo("Seta", _busMarker), Vector2.one * 0.5f, Vector2.zero, Vector2.one * size).gameObject.AddComponent<RawImage>();
            image.texture = Arrow();
            image.color = color;
            image.raycastTarget = false;
        }

        static unsafe Texture2D Arrow()
        {
            const int Side = 128;
            if (_arrow != null && !_arrow.WasCollected) return _arrow;
            _arrow = new Texture2D(Side, Side, TextureFormat.RGBA32, false)
            {
                name = "PBSLoaderCommonInterface_SetaDoMapa",
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontUnloadUnusedAsset,
            };
            byte[] pixels = MarkerShape.Arrow(Side);
            fixed (byte* p = pixels) _arrow.LoadRawTextureDataImpl((IntPtr)p, pixels.Length);
            _arrow.Apply(false, true);
            return _arrow;
        }

        static void BuildControls(RectTransform root)
        {
            _controls = Kit.Ancorar(Kit.Novo("Controles", root), new Vector2(1f, 0f), new Vector2(-28f, Kit.AlturaRodape + 28f), new Vector2(200f, 0f));
            Kit.Fundo(_controls, Theme.Solido, Theme.Painel);
            Kit.Contorno(_controls, Theme.LinhaForte);
            Kit.Coluna(_controls, 8f, 12);
            _controls.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            RectTransform zoom = Kit.Novo("Zoom", _controls);
            Kit.Linha(zoom, 8f);
            Kit.Tam(zoom, -1, 44);
            Kit.Tam(Kit.NovoBotao(zoom, null, Ico.Adicionar, Estilo.Icone, () => ZoomByButton(ButtonZoom), 44).btn, -1, 44, 1);
            Kit.Tam(Kit.NovoBotao(zoom, null, Ico.Remover, Estilo.Icone, () => ZoomByButton(1f / ButtonZoom), 44).btn, -1, 44, 1);
            Kit.NovoBotao(_controls, UiText.Get("map.my_bus"), Ico.Onibus, Estilo.Secundario, ShowBus, 44);
            Kit.NovoBotao(_controls, UiText.Get("map.whole_map"), Ico.Globo, Estilo.Secundario, ShowWholeMap, 44);
        }
    }
}
