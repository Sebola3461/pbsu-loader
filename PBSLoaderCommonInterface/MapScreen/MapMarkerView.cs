using PBSLoaderCommonInterface.MapView;
using UnityEngine;
using UnityEngine.UI;

namespace PBSLoaderCommonInterface.MapScreen
{
    /// <summary>Seta com contorno branco e, para os outros jogadores, o nome embaixo.</summary>
    internal sealed class MapMarkerView
    {
        const float ArrowSize = 34f, OutlineSize = 46f, NameOffset = 28f;

        static Texture2D _arrow;

        readonly RectTransform _root, _direction;

        internal MapMarkerView(Transform parent, Color color, string name)
        {
            (Color, Name) = (color, name);
            _root = Kit.Ancorar(Kit.Novo("Marcador", parent), Vector2.one * 0.5f, Vector2.zero, Vector2.zero);
            _direction = Kit.Ancorar(Kit.Novo("Direcao", _root), Vector2.one * 0.5f, Vector2.zero, Vector2.zero);
            AddArrow(OutlineSize, Color.white);
            AddArrow(ArrowSize, color);
            if (name.Length > 0) AddName(name);
        }

        internal Color Color { get; }
        internal string Name { get; }

        internal void Show(bool visible)
        {
            if (_root.gameObject.activeSelf != visible) _root.gameObject.SetActive(visible);
        }

        internal void Place(MapViewport viewport, Vector3 mapPosition, float headingDegrees)
        {
            (float x, float y) = viewport.ToView(mapPosition.x, mapPosition.z);
            _root.anchoredPosition = new Vector2(x, y);
            _direction.localEulerAngles = new Vector3(0f, 0f, -headingDegrees);
        }

        internal void Destroy() => Object.Destroy(_root.gameObject);

        void AddArrow(float size, Color color)
        {
            var image = Kit.Ancorar(Kit.Novo("Seta", _direction), Vector2.one * 0.5f, Vector2.zero, Vector2.one * size).gameObject.AddComponent<RawImage>();
            image.texture = Arrow();
            image.color = color;
            image.raycastTarget = false;
        }

        void AddName(string name)
        {
            RectTransform plate = Kit.Ancorar(Kit.Novo("Nome", _root), Vector2.one * 0.5f, new Vector2(0f, -NameOffset), Vector2.zero);
            plate.pivot = new Vector2(0.5f, 1f);
            Kit.Fundo(plate, Theme.Solido, Theme.Alfa(Theme.PaginaFundo, 0.88f)).raycastTarget = false;
            Kit.Pad(Kit.Linha(plate, 0f), 8, 8, 3, 3);
            var fitter = plate.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Text label = Kit.Texto(plate, "", 14, Theme.Texto, true, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = name;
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
            fixed (byte* p = pixels) _arrow.LoadRawTextureDataImpl((System.IntPtr)p, pixels.Length);
            _arrow.Apply(false, true);
            return _arrow;
        }
    }
}
