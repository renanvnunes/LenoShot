using System.Diagnostics;
using LenoShot.Capture;
using LenoShot.Recording;
using SkiaSharp;

namespace LenoShot.Services;

/// <summary>Formato de imagem que o LenoShot sabe gravar.</summary>
public sealed record ImageFormat(string Key, string Label, string Extension, string Mime, bool NeedsFfmpeg)
{
    public static readonly ImageFormat Png = new("png", "PNG", ".png", "image/png", false);
    public static readonly ImageFormat Jpeg = new("jpg", "JPG", ".jpg", "image/jpeg", false);
    public static readonly ImageFormat WebP = new("webp", "WebP", ".webp", "image/webp", false);
    public static readonly ImageFormat Avif = new("avif", "AVIF", ".avif", "image/avif", true);
    public static readonly ImageFormat Gif = new("gif", "GIF", ".gif", "image/gif", true);
    public static readonly ImageFormat Bmp = new("bmp", "BMP", ".bmp", "image/bmp", false);
    public static readonly ImageFormat Tiff = new("tiff", "TIFF", ".tiff", "image/tiff", true);
    public static readonly ImageFormat Ico = new("ico", "ICO", ".ico", "image/x-icon", false);

    /// <summary>Destinos do menu de conversão, na ordem em que aparecem (sentido horário a partir do topo).</summary>
    public static readonly ImageFormat[] All = [Png, Jpeg, WebP, Avif, Gif, Bmp, Tiff, Ico];

    /// <summary>Formato de um arquivo pela extensão (null se não for um dos que gravamos).</summary>
    public static ImageFormat? FromPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => Png,
        ".jpg" or ".jpeg" or ".jfif" => Jpeg,
        ".webp" => WebP,
        ".avif" => Avif,
        ".gif" => Gif,
        ".bmp" => Bmp,
        ".tif" or ".tiff" => Tiff,
        ".ico" => Ico,
        _ => null,
    };
}

/// <summary>
/// Leitura e gravação de imagens. PNG, JPG, WebP, BMP, GIF e ICO são lidos pelo Skia; TIFF, AVIF
/// e HEIC passam pelo ffmpeg (que já acompanha o app). A gravação usa o Skia para PNG/JPG/WebP,
/// código próprio para BMP/ICO e o ffmpeg para GIF/TIFF/AVIF.
/// </summary>
public static class ImageIO
{
    /// <summary>Extensões aceitas para abrir (editar, converter, copiar Base64).</summary>
    public static readonly string[] InputExtensions =
        [".png", ".jpg", ".jpeg", ".jfif", ".webp", ".bmp", ".gif", ".ico", ".tif", ".tiff", ".avif", ".heic", ".heif"];

    /// <summary>Tipos MIME correspondentes (integração com o gerenciador de arquivos).</summary>
    public static readonly string[] InputMimeTypes =
        ["image/png", "image/jpeg", "image/webp", "image/bmp", "image/gif", "image/x-icon", "image/vnd.microsoft.icon",
         "image/tiff", "image/avif", "image/heic", "image/heif"];

    public static bool IsSupported(string path) =>
        InputExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    private static readonly string[] SkiaExtensions = [".png", ".jpg", ".jpeg", ".jfif", ".webp", ".bmp", ".gif", ".ico"];

    // ───────────── Leitura ─────────────

    /// <summary>
    /// Lê a imagem como BGRA pré-multiplicado, já girada conforme o EXIF (fotos de celular).
    /// Devolve null se não for possível ler.
    /// </summary>
    public static async Task<SKBitmap?> LoadAsync(string path, CancellationToken cancel = default)
    {
        if (!File.Exists(path))
            return null;

        if (SkiaExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            var direct = await Task.Run(() => DecodeWithSkia(path), cancel);
            if (direct is not null)
                return direct;
        }

        // Formatos que o Skia não lê (ou arquivo com extensão errada): o ffmpeg converte para PNG
        var temp = Path.Combine(Path.GetTempPath(), $"lenoshot-{Guid.NewGuid():N}.png");
        try
        {
            var error = await RunFfmpegAsync(["-y", "-i", path, "-frames:v", "1", "-c:v", "png", temp], cancel);
            return error is null && File.Exists(temp) ? await Task.Run(() => DecodeWithSkia(temp), cancel) : null;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Lê uma imagem já em memória (ex.: PNG vindo da área de transferência).</summary>
    public static SKBitmap? Decode(byte[] data)
    {
        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream);
        return codec is null ? null : DecodeCodec(codec);
    }

    private static SKBitmap? DecodeWithSkia(string path)
    {
        using var codec = SKCodec.Create(path);
        return codec is null ? null : DecodeCodec(codec);
    }

    private static SKBitmap? DecodeCodec(SKCodec codec)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            return null;
        }
        return ApplyOrigin(bitmap, codec.EncodedOrigin);
    }

    /// <summary>Gira/espelha conforme a orientação do EXIF, para a foto aparecer em pé.</summary>
    private static SKBitmap ApplyOrigin(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
            return source;

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var w = swap ? source.Height : source.Width;
        var h = swap ? source.Width : source.Height;
        var rotated = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(rotated))
        {
            // Rotação positiva do Skia = sentido horário (y para baixo): R90(x, y) = (−y, x)
            switch (origin)
            {
                case SKEncodedOrigin.TopRight: // espelhada na horizontal
                    canvas.Translate(w, 0); canvas.Scale(-1, 1); break;
                case SKEncodedOrigin.BottomRight: // 180°
                    canvas.Translate(w, h); canvas.RotateDegrees(180); break;
                case SKEncodedOrigin.BottomLeft: // espelhada na vertical
                    canvas.Translate(0, h); canvas.Scale(1, -1); break;
                case SKEncodedOrigin.LeftTop: // transposta: (x, y) → (y, x)
                    canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
                case SKEncodedOrigin.RightTop: // 90° horário: (x, y) → (w − y, x)
                    canvas.Translate(w, 0); canvas.RotateDegrees(90); break;
                case SKEncodedOrigin.RightBottom: // transversa: (x, y) → (w − y, h − x)
                    canvas.Translate(w, h); canvas.RotateDegrees(-90); canvas.Scale(1, -1); break;
                case SKEncodedOrigin.LeftBottom: // 90° anti-horário: (x, y) → (y, h − x)
                    canvas.Translate(0, h); canvas.RotateDegrees(-90); break;
            }
            canvas.DrawBitmap(source, 0, 0);
        }
        source.Dispose();
        return rotated;
    }

    /// <summary>Pixels BGRA no formato usado pela captura e pelo editor.</summary>
    public static ScreenImage ToScreenImage(SKBitmap bitmap)
    {
        var pixels = bitmap.Bytes; // BGRA premul, linhas contíguas (RowBytes = Width * 4)
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 255) { hasAlpha = true; break; }
        return new ScreenImage(bitmap.Width, bitmap.Height, pixels, hasAlpha);
    }

    // ───────────── Gravação ─────────────

    /// <summary>
    /// Grava <paramref name="bitmap"/> em <paramref name="output"/> no formato pedido.
    /// Devolve null se deu certo, ou a mensagem de erro.
    /// </summary>
    public static async Task<string?> SaveAsync(SKBitmap bitmap, string output, ImageFormat format, int quality = 90,
        CancellationToken cancel = default)
    {
        try
        {
            if (format == ImageFormat.Png || format == ImageFormat.WebP)
                return await Task.Run(() => WriteSkia(bitmap, output, format, quality), cancel);
            if (format == ImageFormat.Jpeg)
            {
                using var flat = Flatten(bitmap); // JPG não tem transparência: fundo branco
                return await Task.Run(() => WriteSkia(flat, output, format, quality), cancel);
            }
            if (format == ImageFormat.Bmp)
            {
                await File.WriteAllBytesAsync(output, EncodeBmp(bitmap), cancel);
                return null;
            }
            if (format == ImageFormat.Ico)
            {
                await File.WriteAllBytesAsync(output, EncodeIco(bitmap), cancel);
                return null;
            }
            return await SaveWithFfmpegAsync(bitmap, output, format, quality, cancel);
        }
        catch (OperationCanceledException)
        {
            return "Cancelado";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static string? WriteSkia(SKBitmap bitmap, string output, ImageFormat format, int quality)
    {
        var skFormat = format == ImageFormat.Jpeg ? SKEncodedImageFormat.Jpeg
            : format == ImageFormat.WebP ? SKEncodedImageFormat.Webp
            : SKEncodedImageFormat.Png;
        using var data = bitmap.Encode(skFormat, format == ImageFormat.Png ? 100 : quality);
        if (data is null)
            return $"Não foi possível codificar {format.Label}";
        using var file = File.Create(output);
        data.SaveTo(file);
        return null;
    }

    /// <summary>Compõe a imagem sobre fundo branco (para formatos sem transparência).</summary>
    private static SKBitmap Flatten(SKBitmap bitmap)
    {
        var flat = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(flat);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(bitmap, 0, 0);
        return flat;
    }

    /// <summary>BMP 24 bits (sem transparência, o mais compatível).</summary>
    private static byte[] EncodeBmp(SKBitmap bitmap)
    {
        using var flat = Flatten(bitmap);
        var w = flat.Width;
        var h = flat.Height;
        var rowSize = (w * 3 + 3) & ~3;
        var imageSize = rowSize * h;
        var data = new byte[54 + imageSize];
        void Int(int offset, int value) => BitConverter.TryWriteBytes(data.AsSpan(offset, 4), value);
        void Short(int offset, short value) => BitConverter.TryWriteBytes(data.AsSpan(offset, 2), value);

        data[0] = (byte)'B';
        data[1] = (byte)'M';
        Int(2, data.Length);
        Int(10, 54);
        Int(14, 40);
        Int(18, w);
        Int(22, h); // positivo: linhas de baixo para cima
        Short(26, 1);
        Short(28, 24);
        Int(34, imageSize);
        Int(38, 2835); // 72 dpi
        Int(42, 2835);

        var src = flat.Bytes;
        for (var y = 0; y < h; y++)
        {
            var dst = 54 + (h - 1 - y) * rowSize;
            var row = y * flat.RowBytes;
            for (var x = 0; x < w; x++)
            {
                data[dst + x * 3] = src[row + x * 4];
                data[dst + x * 3 + 1] = src[row + x * 4 + 1];
                data[dst + x * 3 + 2] = src[row + x * 4 + 2];
            }
        }
        return data;
    }

    /// <summary>ICO com uma imagem PNG dentro (aceito desde o Windows Vista), reduzida a no máximo 256 px.</summary>
    private static byte[] EncodeIco(SKBitmap bitmap)
    {
        var scale = Math.Min(1.0, 256.0 / Math.Max(bitmap.Width, bitmap.Height));
        var w = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        var h = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
        using var resized = scale < 1
            ? bitmap.Resize(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : bitmap.Copy();
        using var png = resized.Encode(SKEncodedImageFormat.Png, 100);
        var pngBytes = png.ToArray();

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        writer.Write((short)0); // reservado
        writer.Write((short)1); // tipo: ícone
        writer.Write((short)1); // uma imagem
        writer.Write((byte)(w >= 256 ? 0 : w));
        writer.Write((byte)(h >= 256 ? 0 : h));
        writer.Write((byte)0); // paleta
        writer.Write((byte)0);
        writer.Write((short)1); // planos
        writer.Write((short)32); // bits por pixel
        writer.Write(pngBytes.Length);
        writer.Write(22); // onde começa a imagem (6 + 16)
        writer.Write(pngBytes);
        writer.Flush();
        return ms.ToArray();
    }

    private static async Task<string?> SaveWithFfmpegAsync(SKBitmap bitmap, string output, ImageFormat format, int quality,
        CancellationToken cancel)
    {
        if (ScreenRecorder.FindFfmpeg() is null)
            return "O ffmpeg não foi encontrado";

        var temp = Path.Combine(Path.GetTempPath(), $"lenoshot-{Guid.NewGuid():N}.png");
        try
        {
            var error = await Task.Run(() => WriteSkia(bitmap, temp, ImageFormat.Png, 100), cancel);
            if (error is not null)
                return error;

            List<string> args = ["-y", "-i", temp];
            if (format == ImageFormat.Gif)
                args.AddRange(["-vf", "split[a][b];[a]palettegen=reserve_transparent=1[p];[b][p]paletteuse", "-frames:v", "1"]);
            else if (format == ImageFormat.Tiff)
                args.AddRange(["-c:v", "tiff", "-compression_algo", "deflate", "-pix_fmt", "rgba"]);
            else if (format == ImageFormat.Avif)
            {
                var encoder = await AvifEncoderAsync();
                if (encoder is null)
                    return "O ffmpeg instalado não grava AVIF";
                // qualidade 0–100 → CRF (menor = melhor)
                var crf = (int)Math.Round(63 - quality * 0.53);
                args.AddRange(["-c:v", encoder, "-crf", crf.ToString(), "-pix_fmt", "yuv420p", "-frames:v", "1"]);
                if (encoder == "libaom-av1")
                    args.AddRange(["-still-picture", "1", "-cpu-used", "6"]);
            }
            args.Add(output);
            return await RunFfmpegAsync(args, cancel);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ───────────── ffmpeg ─────────────

    private static Task<string?>? s_avifEncoder;

    /// <summary>Codificador AV1 disponível no ffmpeg (null se não há; ex.: build sem libaom/SVT).</summary>
    public static Task<string?> AvifEncoderAsync() => s_avifEncoder ??= Task.Run(async () =>
    {
        if (ScreenRecorder.FindFfmpeg() is not { } ffmpeg)
            return null;
        try
        {
            var psi = new ProcessStartInfo(ffmpeg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-hide_banner");
            psi.ArgumentList.Add("-encoders");
            using var process = Process.Start(psi);
            if (process is null)
                return null;
            var stderr = process.StandardError.ReadToEndAsync();
            var list = await process.StandardOutput.ReadToEndAsync();
            await stderr;
            await process.WaitForExitAsync();
            foreach (var name in new[] { "libaom-av1", "libsvtav1", "librav1e" })
                if (list.Contains($" {name} "))
                    return name;
        }
        catch { /* sem ffmpeg utilizável */ }
        return (string?)null;
    });

    /// <summary>O formato pode ser gravado neste computador?</summary>
    public static async Task<bool> CanWriteAsync(ImageFormat format)
    {
        if (!format.NeedsFfmpeg)
            return true;
        if (ScreenRecorder.FindFfmpeg() is null)
            return false;
        return format != ImageFormat.Avif || await AvifEncoderAsync() is not null;
    }

    /// <summary>Roda o ffmpeg; devolve null se deu certo, ou o fim do log de erro.</summary>
    private static async Task<string?> RunFfmpegAsync(IEnumerable<string> args, CancellationToken cancel)
    {
        if (ScreenRecorder.FindFfmpeg() is not { } ffmpeg)
            return "O ffmpeg não foi encontrado";

        var psi = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var process = Process.Start(psi);
        if (process is null)
            return "Não foi possível iniciar o ffmpeg";
        try
        {
            var log = await process.StandardError.ReadToEndAsync(cancel);
            await process.WaitForExitAsync(cancel);
            if (process.ExitCode == 0)
                return null;
            log = log.Trim();
            return log.Length > 300 ? log[^300..] : log.Length > 0 ? log : $"ffmpeg saiu com código {process.ExitCode}";
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(); } catch { /* já saiu */ }
            throw;
        }
    }

    // ───────────── Utilidades ─────────────

    /// <summary>Caminho livre: "foto.webp", e se existir "foto (1).webp", "foto (2).webp"…</summary>
    public static string UniquePath(string path)
    {
        if (!File.Exists(path))
            return path;
        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate))
                return candidate;
        }
    }

    /// <summary>MIME do arquivo pela extensão (para o data URI do Base64).</summary>
    public static string MimeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".heic" => "image/heic",
        ".heif" => "image/heif",
        _ => ImageFormat.FromPath(path)?.Mime ?? "application/octet-stream",
    };

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* arquivo temporário */ }
    }
}
