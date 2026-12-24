using System;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>
    /// Parte do mapa que aparece na tela. As posições de tela são contadas a partir do centro da área do mapa, com o norte
    /// para cima.
    /// </summary>
    internal sealed class MapViewport
    {
        const float ClosestUnitsPerPixel = 3f;
        const float StreetUnitsPerMetre = 1.5f;

        readonly MapBounds _bounds;
        readonly float _closestScale;
        float _width = 1f, _height = 1f;

        internal MapViewport(MapBounds bounds, float metresPerPixel)
        {
            _bounds = bounds;
            _closestScale = ClosestUnitsPerPixel / metresPerPixel;
            Fit();
        }

        internal float CenterX { get; private set; }
        internal float CenterZ { get; private set; }

        /// <summary>Unidades de tela por metro.</summary>
        internal float Scale { get; private set; }

        internal bool ShowsWholeMap => Scale <= FitScale * 1.001f;

        float FitScale => MathF.Min(_width / _bounds.Width, _height / _bounds.Depth);
        float ClosestScale => MathF.Max(FitScale, _closestScale);

        internal void Resize(float width, float height)
        {
            if (width < 1f || height < 1f || (width == _width && height == _height)) return;
            bool whole = ShowsWholeMap;
            (_width, _height) = (width, height);
            if (whole) Fit();
            else MoveTo(CenterX, CenterZ, Scale);
        }

        internal void Fit() => MoveTo((_bounds.MinX + _bounds.MaxX) / 2f, (_bounds.MinZ + _bounds.MaxZ) / 2f, FitScale);

        /// <summary>Aproxima ou afasta mantendo parado o ponto do mapa que está sob a posição dada.</summary>
        internal void ZoomBy(float factor, float viewX, float viewY)
        {
            float x = CenterX + viewX / Scale, z = CenterZ + viewY / Scale;
            float scale = Math.Clamp(Scale * factor, FitScale, ClosestScale);
            MoveTo(x - viewX / scale, z - viewY / scale, scale);
        }

        internal void Pan(float viewX, float viewY) => MoveTo(CenterX - viewX / Scale, CenterZ - viewY / Scale, Scale);

        /// <summary>Centraliza um ponto, chegando perto o bastante para ver as ruas.</summary>
        internal void ShowStreetsAt(float x, float z) => MoveTo(x, z, MathF.Max(Scale, StreetUnitsPerMetre));

        internal void CenterOn(float x, float z) => MoveTo(x, z, Scale);

        internal (float X, float Y) ToView(float x, float z) => ((x - CenterX) * Scale, (z - CenterZ) * Scale);

        void MoveTo(float x, float z, float scale)
        {
            Scale = Math.Clamp(scale, FitScale, ClosestScale);
            CenterX = KeepInside(x, _bounds.MinX, _bounds.MaxX, _width / Scale / 2f);
            CenterZ = KeepInside(z, _bounds.MinZ, _bounds.MaxZ, _height / Scale / 2f);
        }

        static float KeepInside(float center, float minimum, float maximum, float halfView) =>
            maximum - minimum <= halfView * 2f ? (minimum + maximum) / 2f : Math.Clamp(center, minimum + halfView, maximum - halfView);
    }
}
