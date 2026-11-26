using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PBSLoaderCommonExtra.Core.Screens;

/// <summary>Cor RGBA de 8 bits por canal.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>Lê <c>#RRGGBB</c> ou <c>#RRGGBBAA</c>; null se o texto não for uma cor.</summary>
    public static Rgba? Parse(string? text)
    {
        if (text is null || text.Length is not (7 or 9) || text[0] != '#') return null;
        if (!uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value)) return null;
        if (text.Length == 7) value = (value << 8) | 0xFF;
        return new Rgba((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}

/// <summary>
/// Imagem de uma tela do painel, em RGBA com a origem no canto de cima à esquerda. Os desenhos que saem da tela são
/// cortados.
/// </summary>
public sealed class ScreenCanvas
{
    /// <summary>Maior lado aceito, em pixels.</summary>
    public const int MaxSide = 1024;

    /// <summary>Largura de um caractere da fonte, sem o espaço entre eles.</summary>
    public const int GlyphWidth = 5;

    /// <summary>Altura de um caractere da fonte.</summary>
    public const int GlyphHeight = 7;

    /// <summary>Maior escala de texto aceita.</summary>
    public const int MaxTextScale = 8;

    /// <summary>Cria a tela.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Lado menor que 1 ou maior que <see cref="MaxSide"/>.</exception>
    public ScreenCanvas(int width, int height)
    {
        if (width is < 1 or > MaxSide) throw new ArgumentOutOfRangeException(nameof(width));
        if (height is < 1 or > MaxSide) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4];
    }

    /// <summary>Largura em pixels.</summary>
    public int Width { get; }

    /// <summary>Altura em pixels.</summary>
    public int Height { get; }

    /// <summary>RGBA, linha a linha de cima para baixo.</summary>
    public byte[] Pixels { get; }

    /// <summary>Pinta a tela toda.</summary>
    public void Clear(Rgba color) => FillRect(0, 0, Width, Height, color);

    /// <summary>Retângulo cheio, cortado nas bordas.</summary>
    public void FillRect(int x, int y, int width, int height, Rgba color)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
        int x1 = (int)Math.Min(Width, (long)x + Math.Max(0, width)), y1 = (int)Math.Min(Height, (long)y + Math.Max(0, height));
        for (int row = y0; row < y1; row++)
            for (int column = x0; column < x1; column++)
            {
                int i = (row * Width + column) * 4;
                Pixels[i] = color.R;
                Pixels[i + 1] = color.G;
                Pixels[i + 2] = color.B;
                Pixels[i + 3] = color.A;
            }
    }

    /// <summary>Barra de progresso: fundo inteiro e a parte <paramref name="fraction"/> (0 a 1) da esquerda na cor.</summary>
    public void Bar(int x, int y, int width, int height, double fraction, Rgba color, Rgba background)
    {
        FillRect(x, y, width, height, background);
        double clamped = double.IsFinite(fraction) ? Math.Clamp(fraction, 0, 1) : 0;
        FillRect(x, y, (int)Math.Round(width * clamped), height, color);
    }

    /// <summary>
    /// Texto na fonte 5×7, ampliado por <paramref name="scale"/>. Quebra de linha desce uma linha; minúsculas viram
    /// maiúsculas, acentos caem na letra base e caractere fora da fonte vira "?". Devolve a largura desenhada.
    /// </summary>
    public int Text(int x, int y, string text, int scale, Rgba color)
    {
        scale = Math.Clamp(scale, 1, MaxTextScale);
        int startX = x, widest = 0;
        foreach (char c in Fold(text))
        {
            if (c == '\n')
            {
                widest = Math.Max(widest, x - startX);
                x = startX;
                y += (GlyphHeight + 2) * scale;
                continue;
            }

            string[] glyph = Font.TryGetValue(c, out string[]? g) ? g : Font['?'];
            for (int row = 0; row < GlyphHeight; row++)
                for (int column = 0; column < GlyphWidth; column++)
                    if (glyph[row][column] == '#') FillRect(x + column * scale, y + row * scale, scale, scale, color);
            x += (GlyphWidth + 1) * scale;
        }

        return Math.Max(widest, x - startX);
    }

    /// <summary>Largura que <see cref="Text"/> ocuparia numa linha.</summary>
    public static int MeasureText(string text, int scale) => Fold(text).Length * (GlyphWidth + 1) * Math.Clamp(scale, 1, MaxTextScale);

    static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToUpperInvariant(c));
        return builder.ToString();
    }

    static readonly Dictionary<char, string[]> Font = BuildFont();

    static Dictionary<char, string[]> BuildFont()
    {
        // Cada caractere: 7 linhas de 5 colunas ('#' aceso).
        const string data = """
            ' '.....|.....|.....|.....|.....|.....|.....
            '0'.###.|#...#|#..##|#.#.#|##..#|#...#|.###.
            '1'..#..|.##..|..#..|..#..|..#..|..#..|.###.
            '2'.###.|#...#|....#|...#.|..#..|.#...|#####
            '3'#####|...#.|..#..|...#.|....#|#...#|.###.
            '4'...#.|..##.|.#.#.|#..#.|#####|...#.|...#.
            '5'#####|#....|####.|....#|....#|#...#|.###.
            '6'..##.|.#...|#....|####.|#...#|#...#|.###.
            '7'#####|....#|...#.|..#..|.#...|.#...|.#...
            '8'.###.|#...#|#...#|.###.|#...#|#...#|.###.
            '9'.###.|#...#|#...#|.####|....#|...#.|.##..
            'A'.###.|#...#|#...#|#####|#...#|#...#|#...#
            'B'####.|#...#|#...#|####.|#...#|#...#|####.
            'C'.###.|#...#|#....|#....|#....|#...#|.###.
            'D'###..|#..#.|#...#|#...#|#...#|#..#.|###..
            'E'#####|#....|#....|####.|#....|#....|#####
            'F'#####|#....|#....|####.|#....|#....|#....
            'G'.###.|#...#|#....|#.###|#...#|#...#|.####
            'H'#...#|#...#|#...#|#####|#...#|#...#|#...#
            'I'.###.|..#..|..#..|..#..|..#..|..#..|.###.
            'J'..###|...#.|...#.|...#.|...#.|#..#.|.##..
            'K'#...#|#..#.|#.#..|##...|#.#..|#..#.|#...#
            'L'#....|#....|#....|#....|#....|#....|#####
            'M'#...#|##.##|#.#.#|#.#.#|#...#|#...#|#...#
            'N'#...#|#...#|##..#|#.#.#|#..##|#...#|#...#
            'O'.###.|#...#|#...#|#...#|#...#|#...#|.###.
            'P'####.|#...#|#...#|####.|#....|#....|#....
            'Q'.###.|#...#|#...#|#...#|#.#.#|#..#.|.##.#
            'R'####.|#...#|#...#|####.|#.#..|#..#.|#...#
            'S'.####|#....|#....|.###.|....#|....#|####.
            'T'#####|..#..|..#..|..#..|..#..|..#..|..#..
            'U'#...#|#...#|#...#|#...#|#...#|#...#|.###.
            'V'#...#|#...#|#...#|#...#|#...#|.#.#.|..#..
            'W'#...#|#...#|#...#|#.#.#|#.#.#|#.#.#|.#.#.
            'X'#...#|#...#|.#.#.|..#..|.#.#.|#...#|#...#
            'Y'#...#|#...#|.#.#.|..#..|..#..|..#..|..#..
            'Z'#####|....#|...#.|..#..|.#...|#....|#####
            '.'.....|.....|.....|.....|.....|.##..|.##..
            ','.....|.....|.....|.....|.##..|..#..|.#...
            ':'.....|.##..|.##..|.....|.##..|.##..|.....
            ';'.....|.##..|.##..|.....|.##..|..#..|.#...
            '-'.....|.....|.....|#####|.....|.....|.....
            '+'.....|..#..|..#..|#####|..#..|..#..|.....
            '/'.....|....#|...#.|..#..|.#...|#....|.....
            '%'##...|##..#|...#.|..#..|.#...|#..##|...##
            '('...#.|..#..|.#...|.#...|.#...|..#..|...#.
            ')'.#...|..#..|...#.|...#.|...#.|..#..|.#...
            '!'..#..|..#..|..#..|..#..|..#..|.....|..#..
            '?'.###.|#...#|....#|...#.|..#..|.....|..#..
            '='.....|.....|#####|.....|#####|.....|.....
            '<'...#.|..#..|.#...|#....|.#...|..#..|...#.
            '>'.#...|..#..|...#.|....#|...#.|..#..|.#...
            '_'.....|.....|.....|.....|.....|.....|#####
            '°'.##..|#..#.|#..#.|.##..|.....|.....|.....
            '#'.#.#.|.#.#.|#####|.#.#.|#####|.#.#.|.#.#.
            '*'.....|#.#.#|.###.|#####|.###.|#.#.#|.....
            """;
        var font = new Dictionary<char, string[]>();
        foreach (string line in data.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length < 4) continue;
            font[trimmed[1]] = trimmed.Substring(3).Split('|');
        }

        return font;
    }
}
