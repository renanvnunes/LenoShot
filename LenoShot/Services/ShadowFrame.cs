using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace LenoShot.Services;

/// <summary>Ajustes da moldura: arredondamento dos cantos (px) e intensidade da sombra (0–100).</summary>
public sealed record ShadowOptions(int Radius, int Intensity);

/// <summary>Moldura simples para a captura: cantos arredondados e uma sombra suave sobre fundo transparente.</summary>
public static class ShadowFrame
{
    /// <summary>Devolve uma imagem nova com a moldura; a original continua com quem chamou.</summary>
    /// <param name="scale">Reduz tudo na mesma proporção (usado na pré-visualização, que é uma miniatura).</param>
    public static Bitmap Apply(Bitmap source, ShadowOptions options, double scale = 1)
    {
        var intensity = Math.Clamp(options.Intensity, 0, 100);
        var blur = (10 + intensity * 0.5) * scale;
        var offset = blur * 0.3;
        var margin = (int)Math.Ceiling(blur + offset + 12 * scale);
        var alpha = (byte)(50 + intensity * 1.3);

        var size = source.PixelSize;
        var width = Math.Max(1, size.Width * scale);
        var height = Math.Max(1, size.Height * scale);
        var total = new PixelSize((int)Math.Ceiling(width) + margin * 2, (int)Math.Ceiling(height) + margin * 2);
        var frame = new RenderTargetBitmap(total, new Vector(96, 96));
        var area = new Rect(margin, margin, width, height);
        var rounded = new RoundedRect(area, Math.Max(0, options.Radius * scale));

        using (var context = frame.CreateDrawingContext())
        {
            if (intensity > 0)
            {
                var shadow = new BoxShadows(
                    new BoxShadow { OffsetX = 0, OffsetY = offset, Blur = blur, Spread = 0, Color = Color.FromArgb(alpha, 0, 0, 0) },
                    [new BoxShadow { OffsetX = 0, OffsetY = 2 * scale, Blur = 6 * scale, Spread = 0, Color = Color.FromArgb((byte)(alpha / 2), 0, 0, 0) }]);
                context.DrawRectangle(Brushes.Black, null, rounded, shadow);
            }
            using (context.PushClip(rounded))
                context.DrawImage(source, new Rect(0, 0, size.Width, size.Height), area);
        }
        return frame;
    }
}
