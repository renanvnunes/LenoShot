using System.Diagnostics;
using System.Text;

namespace LenoShot.Services.Ocr;

/// <summary>
/// OCR pelo programa <c>tesseract</c> (como o ffmpeg, é um executável externo). A imagem vai por um
/// arquivo temporário em formato PGM (tons de cinza, sem compressão), apagado logo depois.
/// </summary>
public sealed class TesseractOcrEngine : IOcrEngine
{
    private static readonly string[] PreferredLanguages = ["por", "eng"];
    private readonly string? _exe = FindTesseract();
    private string? _languages;

    public bool IsAvailable => _exe is not null;

    public string InstallHint => OperatingSystem.IsWindows()
        ? "O Tesseract não foi encontrado. Instale com:  winget install UB-Mannheim.TesseractOCR"
        : "O Tesseract não foi encontrado. Instale com:  sudo apt install tesseract-ocr tesseract-ocr-por";

    public async Task<OcrResult> RecognizeAsync(GrayImage image, CancellationToken cancel = default)
    {
        if (_exe is null)
            return new OcrResult(null, InstallHint);

        var input = Path.Combine(Path.GetTempPath(), $"lenoshot-ocr-{Guid.NewGuid():N}.pgm");
        try
        {
            await WritePgmAsync(input, image, cancel);
            var languages = await GetLanguagesAsync(cancel);

            var psi = new ProcessStartInfo(_exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { input, "stdout", "-l", languages, "--psm", "6" }.Concat(DataDirArguments()))
                psi.ArgumentList.Add(a);

            using var process = Process.Start(psi);
            if (process is null)
                return new OcrResult(null, "Não foi possível iniciar o Tesseract");

            var error = process.StandardError.ReadToEndAsync(cancel);
            var text = await process.StandardOutput.ReadToEndAsync(cancel);
            try
            {
                await process.WaitForExitAsync(cancel);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { /* já encerrou */ }
                throw;
            }

            if (process.ExitCode != 0)
            {
                var message = (await error).Trim();
                return new OcrResult(null, string.IsNullOrEmpty(message) ? $"O Tesseract terminou com erro {process.ExitCode}" : message);
            }
            return new OcrResult(Clean(text), null);
        }
        catch (OperationCanceledException)
        {
            return new OcrResult(null, "Cancelado");
        }
        catch (Exception ex)
        {
            return new OcrResult(null, ex.Message);
        }
        finally
        {
            try { File.Delete(input); } catch { /* arquivo temporário */ }
        }
    }

    /// <summary>Remove espaços sobrando e linhas vazias repetidas.</summary>
    private static string Clean(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).ToList();
        var result = new StringBuilder();
        var blank = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                if (++blank > 1)
                    continue;
            }
            else
                blank = 0;
            result.AppendLine(line);
        }
        return result.ToString().Trim();
    }

    private static async Task WritePgmAsync(string path, GrayImage image, CancellationToken cancel)
    {
        await using var file = File.Create(path);
        var header = Encoding.ASCII.GetBytes($"P5\n{image.Width} {image.Height}\n255\n");
        await file.WriteAsync(header, cancel);
        await file.WriteAsync(image.Pixels, cancel);
    }

    /// <summary>Usa português e inglês se estiverem instalados; senão, o que houver.</summary>
    private async Task<string> GetLanguagesAsync(CancellationToken cancel)
    {
        if (_languages is not null)
            return _languages;

        var installed = new HashSet<string>();
        try
        {
            var psi = new ProcessStartInfo(_exe!)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in DataDirArguments().Append("--list-langs"))
                psi.ArgumentList.Add(a);
            using var process = Process.Start(psi);
            if (process is not null)
            {
                var output = await process.StandardOutput.ReadToEndAsync(cancel);
                await process.WaitForExitAsync(cancel);
                foreach (var line in output.Split('\n').Skip(1))
                    if (line.Trim() is { Length: > 0 } code)
                        installed.Add(code);
            }
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            // sem a lista, tenta o padrão do Tesseract
        }

        var chosen = PreferredLanguages.Where(installed.Contains).ToList();
        if (chosen.Count == 0)
            chosen = installed.Where(l => l != "osd").Take(1).ToList();
        return _languages = chosen.Count > 0 ? string.Join('+', chosen) : "eng";
    }

    /// <summary>Se o Tesseract é o que vem junto do LenoShot, usa os idiomas da pasta dele.</summary>
    private IEnumerable<string> DataDirArguments()
    {
        var dir = _exe is null ? null : Path.Combine(Path.GetDirectoryName(_exe)!, "tessdata");
        return dir is not null && Directory.Exists(dir) && _exe!.StartsWith(AppContext.BaseDirectory, StringComparison.Ordinal)
            ? ["--tessdata-dir", dir]
            : [];
    }

    private static string? FindTesseract()
    {
        var name = OperatingSystem.IsWindows() ? "tesseract.exe" : "tesseract";

        // Junto do programa (instalador do Windows) e depois no PATH
        var local = Path.Combine(AppContext.BaseDirectory, "tesseract", name);
        if (File.Exists(local))
            return local;

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                var candidate = Path.Combine(dir, name);
                if (dir.Length > 0 && File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // entrada inválida no PATH
            }
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
            {
                if (string.IsNullOrEmpty(root))
                    continue;
                var candidate = Path.Combine(root, "Tesseract-OCR", name);
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        return null;
    }
}
