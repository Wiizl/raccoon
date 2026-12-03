using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.Rendering;

/// <summary>
/// A tiny 5x7 pixel font for short labels such as the version number, so text needs no SpriteFont (no content pipeline).
/// <see cref="Render"/> turns a string into a white-on-transparent texture; draw it scaled up with <see cref="SamplerState.PointClamp"/>.
/// Covers digits, '.', '-', space and the letters of "Version"; other characters are skipped.
/// </summary>
public static class PixelText
{
    private const int Height = 7;

    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['0'] = ["01110", "10001", "10011", "10101", "11001", "10001", "01110"],
        ['1'] = ["00100", "01100", "00100", "00100", "00100", "00100", "01110"],
        ['2'] = ["01110", "10001", "00001", "00010", "00100", "01000", "11111"],
        ['3'] = ["11110", "00001", "00001", "01110", "00001", "00001", "11110"],
        ['4'] = ["00010", "00110", "01010", "10010", "11111", "00010", "00010"],
        ['5'] = ["11111", "10000", "11110", "00001", "00001", "10001", "01110"],
        ['6'] = ["00110", "01000", "10000", "11110", "10001", "10001", "01110"],
        ['7'] = ["11111", "00001", "00010", "00100", "01000", "01000", "01000"],
        ['8'] = ["01110", "10001", "10001", "01110", "10001", "10001", "01110"],
        ['9'] = ["01110", "10001", "10001", "01111", "00001", "00010", "01100"],
        ['.'] = ["00", "00", "00", "00", "00", "11", "11"],
        ['-'] = ["000", "000", "000", "111", "000", "000", "000"],
        ['v'] = ["00000", "00000", "10001", "10001", "10001", "01010", "00100"],
        ['V'] = ["10001", "10001", "10001", "10001", "10001", "01010", "00100"],
        ['e'] = ["00000", "00000", "01110", "10001", "11111", "10000", "01110"],
        ['r'] = ["00000", "00000", "10110", "11001", "10000", "10000", "10000"],
        ['s'] = ["00000", "00000", "01111", "10000", "01110", "00001", "11110"],
        ['i'] = ["1", "0", "1", "1", "1", "1", "1"],
        ['o'] = ["00000", "00000", "01110", "10001", "10001", "10001", "01110"],
        ['n'] = ["00000", "00000", "10110", "11001", "10001", "10001", "10001"],
        [' '] = ["000", "000", "000", "000", "000", "000", "000"],
    };

    /// <summary>The string as a texture, one texel per font pixel, glyphs one pixel apart.</summary>
    public static Texture2D Render(GraphicsDevice device, string text)
    {
        var glyphs = text.Where(Glyphs.ContainsKey).Select(c => Glyphs[c]).ToList();
        int width = Math.Max(1, glyphs.Sum(g => g[0].Length + 1) - 1);
        var data = new Color[width * Height];
        int x0 = 0;
        foreach (var g in glyphs)
        {
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < g[y].Length; x++)
                    if (g[y][x] == '1') data[y * width + x0 + x] = Color.White;
            x0 += g[0].Length + 1;
        }
        var texture = new Texture2D(device, width, Height);
        texture.SetData(data);
        return texture;
    }
}
