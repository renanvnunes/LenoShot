using Avalonia.Media;

namespace LenoShot.ColorPicker;

/// <summary>Formas de escrever uma cor ao copiar: #RRGGBB, rgb(r, g, b) e hsl(h, s%, l%).</summary>
public static class ColorFormat
{
    public static readonly string[] Names = ["HEX", "RGB", "HSL"];

    public static string Format(Color c, int format) => format switch
    {
        1 => $"rgb({c.R}, {c.G}, {c.B})",
        2 => Hsl(c),
        _ => $"#{c.R:X2}{c.G:X2}{c.B:X2}",
    };

    private static string Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        double h = 0, s = 0;
        if (max != min)
        {
            var d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0)
              : max == g ? (b - r) / d + 2
              : (r - g) / d + 4;
            h *= 60;
        }
        return $"hsl({Math.Round(h)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";
    }
}
