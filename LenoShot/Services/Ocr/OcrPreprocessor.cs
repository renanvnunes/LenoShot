using LenoShot.Capture;

namespace LenoShot.Services.Ocr;

/// <summary>
/// Prepara um recorte da tela para o OCR: tons de cinza, fundo claro (inverte temas escuros) e
/// ampliação de textos pequenos. O Tesseract foi feito para documentos e erra mais em prints sem isso.
/// </summary>
public static class OcrPreprocessor
{
    private const int MaxPixels = 12_000_000; // limite da imagem enviada ao motor

    public static GrayImage Prepare(ScreenImage source, int x, int y, int width, int height)
    {
        x = Math.Clamp(x, 0, source.Width - 1);
        y = Math.Clamp(y, 0, source.Height - 1);
        width = Math.Clamp(width, 1, source.Width - x);
        height = Math.Clamp(height, 1, source.Height - y);

        // Cinza (luminância) do recorte
        var gray = new byte[width * height];
        long sum = 0;
        for (var row = 0; row < height; row++)
        {
            var i = (y + row) * source.Stride + x * 4;
            var o = row * width;
            for (var col = 0; col < width; col++, i += 4)
            {
                var v = (source.Pixels[i + 2] * 299 + source.Pixels[i + 1] * 587 + source.Pixels[i] * 114) / 1000;
                gray[o + col] = (byte)v;
                sum += v;
            }
        }

        // Fundo escuro (tema escuro): inverte para texto escuro em fundo claro
        if (sum / (double)gray.Length < 110)
            for (var i = 0; i < gray.Length; i++)
                gray[i] = (byte)(255 - gray[i]);

        // Textos pequenos: amplia 2x (3x se o recorte for bem pequeno)
        var scale = height < 60 ? 3 : height < 700 ? 2 : 1;
        while (scale > 1 && (long)width * height * scale * scale > MaxPixels)
            scale--;
        return scale > 1 ? Upscale(gray, width, height, scale) : new GrayImage(width, height, gray);
    }

    /// <summary>Ampliação bilinear.</summary>
    private static GrayImage Upscale(byte[] src, int w, int h, int scale)
    {
        var nw = w * scale;
        var nh = h * scale;
        var dst = new byte[nw * nh];
        for (var ny = 0; ny < nh; ny++)
        {
            var fy = (ny + 0.5) / scale - 0.5;
            var y0 = Math.Clamp((int)Math.Floor(fy), 0, h - 1);
            var y1 = Math.Min(y0 + 1, h - 1);
            var ty = Math.Clamp(fy - y0, 0, 1);
            for (var nx = 0; nx < nw; nx++)
            {
                var fx = (nx + 0.5) / scale - 0.5;
                var x0 = Math.Clamp((int)Math.Floor(fx), 0, w - 1);
                var x1 = Math.Min(x0 + 1, w - 1);
                var tx = Math.Clamp(fx - x0, 0, 1);
                var top = src[y0 * w + x0] * (1 - tx) + src[y0 * w + x1] * tx;
                var bottom = src[y1 * w + x0] * (1 - tx) + src[y1 * w + x1] * tx;
                dst[ny * nw + nx] = (byte)(top * (1 - ty) + bottom * ty + 0.5);
            }
        }
        return new GrayImage(nw, nh, dst);
    }
}
