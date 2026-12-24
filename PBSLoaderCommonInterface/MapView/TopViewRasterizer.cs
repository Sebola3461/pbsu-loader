using System;
using PBSLoaderCommonInterface.Garagem;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>Aparência de uma parte do modelo: a textura reduzida ou, sem ela, uma cor.</summary>
    internal readonly record struct SurfacePaint(ImagemRgba Texture, byte R, byte G, byte B);

    /// <summary>Desenha de cima só as faces viradas para cima, ficando em cada pixel com a mais alta.</summary>
    internal sealed class TopViewRasterizer
    {
        /// <summary>Quanto a face precisa olhar para cima (1 é horizontal) para entrar no desenho.</summary>
        internal const float MinimumUpward = 0.2f;
        const float SlopeShade = 0.25f;
        const byte OpaqueAlpha = 128;

        readonly int _width, _height;
        readonly float _pixelsPerMetre;
        readonly MapBounds _bounds;
        readonly float[] _top;
        readonly byte[] _rgb;

        internal TopViewRasterizer(MapBounds bounds, float metresPerPixel, (byte R, byte G, byte B) background)
        {
            _pixelsPerMetre = 1f / metresPerPixel;
            _width = Math.Max(1, (int)MathF.Ceiling(bounds.Width * _pixelsPerMetre));
            _height = Math.Max(1, (int)MathF.Ceiling(bounds.Depth * _pixelsPerMetre));
            // Pixels inteiros: a escala fica igual nos dois eixos, também num mapa comprido e estreito.
            _bounds = bounds with { MaxX = bounds.MinX + _width * metresPerPixel, MaxZ = bounds.MinZ + _height * metresPerPixel };
            _top = new float[_width * _height];
            Array.Fill(_top, float.NegativeInfinity);
            _rgb = new byte[_width * _height * MapImage.BytesPerPixel];
            for (int i = 0; i < _rgb.Length; i += MapImage.BytesPerPixel)
                (_rgb[i], _rgb[i + 1], _rgb[i + 2]) = background;
        }

        internal MapImage ToImage() => new(_width, _height, _bounds, _rgb);

        internal void Draw(float[] positions, float[] uvs, int[] triangles, SurfacePaint paint)
        {
            int vertices = positions.Length / 3;
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (a >= vertices || b >= vertices || c >= vertices) continue;
                DrawTriangle(ReadCorner(positions, uvs, a), ReadCorner(positions, uvs, b), ReadCorner(positions, uvs, c), paint);
            }
        }

        readonly record struct SurfacePoint(float X, float Y, float Height, float U, float V);

        SurfacePoint ReadCorner(float[] positions, float[] uvs, int vertex)
        {
            int p = vertex * 3, t = vertex * 2;
            bool textured = uvs != null && t + 1 < uvs.Length;
            return new SurfacePoint((positions[p] - _bounds.MinX) * _pixelsPerMetre, (positions[p + 2] - _bounds.MinZ) * _pixelsPerMetre,
                positions[p + 1], textured ? uvs[t] : 0f, textured ? uvs[t + 1] : 0f);
        }

        void DrawTriangle(in SurfacePoint a, in SurfacePoint b, in SurfacePoint c, in SurfacePaint paint)
        {
            // Área com sinal no plano visto de cima: positiva quando a face olha para cima.
            float doubleArea = (b.Y - a.Y) * (c.X - a.X) - (b.X - a.X) * (c.Y - a.Y);
            if (!(doubleArea > 1e-6f) || !float.IsFinite(doubleArea)) return;
            float upward = Upward(a, b, c, doubleArea);
            if (!(upward >= MinimumUpward)) return;

            int minX = Math.Max(0, (int)MathF.Ceiling(MathF.Min(a.X, MathF.Min(b.X, c.X)) - 0.5f));
            int maxX = Math.Min(_width - 1, (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) - 0.5f));
            int minY = Math.Max(0, (int)MathF.Ceiling(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - 0.5f));
            int maxY = Math.Min(_height - 1, (int)MathF.Floor(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) - 0.5f));
            if (minX > maxX || minY > maxY) return;

            float shade = 1f - SlopeShade + SlopeShade * upward;
            var sampler = new TextureSampler(paint, TexelsPerPixel(a, b, c, doubleArea, paint.Texture));
            float inverse = 1f / doubleArea;
            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;
                    float wa = ((c.Y - b.Y) * (px - b.X) - (c.X - b.X) * (py - b.Y)) * inverse;
                    float wb = ((a.Y - c.Y) * (px - c.X) - (a.X - c.X) * (py - c.Y)) * inverse;
                    float wc = 1f - wa - wb;
                    if (wa < 0f || wb < 0f || wc < 0f) continue;
                    var point = new SurfacePoint(px, py, wa * a.Height + wb * b.Height + wc * c.Height, wa * a.U + wb * b.U + wc * c.U, wa * a.V + wb * b.V + wc * c.V);
                    PaintPixel(y * _width + x, point, sampler, shade);
                }
            }
        }

        void PaintPixel(int pixel, in SurfacePoint point, in TextureSampler sampler, float shade)
        {
            if (point.Height <= _top[pixel] || !sampler.TrySample(point.U, point.V, out byte r, out byte g, out byte b)) return;
            _top[pixel] = point.Height;
            int o = pixel * MapImage.BytesPerPixel;
            _rgb[o] = (byte)(r * shade);
            _rgb[o + 1] = (byte)(g * shade);
            _rgb[o + 2] = (byte)(b * shade);
        }

        // Componente vertical da normal; a altura vai para pixels para as três medidas terem a mesma unidade.
        float Upward(in SurfacePoint a, in SurfacePoint b, in SurfacePoint c, float doubleArea)
        {
            float abHeight = (b.Height - a.Height) * _pixelsPerMetre, acHeight = (c.Height - a.Height) * _pixelsPerMetre;
            float nx = (b.Y - a.Y) * acHeight - abHeight * (c.Y - a.Y);
            float ny = abHeight * (c.X - a.X) - (b.X - a.X) * acHeight;
            return doubleArea / MathF.Sqrt(nx * nx + ny * ny + doubleArea * doubleArea);
        }

        static float TexelsPerPixel(in SurfacePoint a, in SurfacePoint b, in SurfacePoint c, float doubleArea, ImagemRgba texture)
        {
            if (texture == null) return 1f;
            float uvArea = MathF.Abs((b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U)) * texture.w * texture.h;
            return MathF.Sqrt(uvArea / doubleArea);
        }

        readonly struct TextureSampler
        {
            readonly SurfacePaint _paint;
            readonly int _offset, _width, _height;

            internal TextureSampler(in SurfacePaint paint, float texelsPerPixel)
            {
                _paint = paint;
                _offset = 0;
                _width = paint.Texture?.w ?? 0;
                _height = paint.Texture?.h ?? 0;
                if (paint.Texture == null) return;
                for (int level = 1; level < paint.Texture.mips && texelsPerPixel > 1.4f; level++, texelsPerPixel *= 0.5f)
                {
                    _offset += _width * _height * 4;
                    _width = Math.Max(1, _width / 2);
                    _height = Math.Max(1, _height / 2);
                }
            }

            internal bool TrySample(float u, float v, out byte r, out byte g, out byte b)
            {
                (r, g, b) = (_paint.R, _paint.G, _paint.B);
                if (_paint.Texture == null) return true;
                int x = Wrap(u, _width), y = Wrap(v, _height);
                int o = _offset + (y * _width + x) * 4;
                byte[] pixels = _paint.Texture.dados;
                if (pixels[o + 3] < OpaqueAlpha) return false;
                (r, g, b) = (pixels[o], pixels[o + 1], pixels[o + 2]);
                return true;
            }

            static int Wrap(float coordinate, int size)
            {
                float fraction = coordinate - MathF.Floor(coordinate);
                return float.IsFinite(fraction) ? Math.Min(size - 1, (int)(fraction * size)) : 0;
            }
        }
    }
}
