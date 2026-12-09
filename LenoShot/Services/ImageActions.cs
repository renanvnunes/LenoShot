using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using LenoShot.Capture;
using LenoShot.Controls;
using LenoShot.Editor;
using SkiaSharp;

namespace LenoShot.Services;

/// <summary>
/// Ações sobre arquivos de imagem: abrir no editor, colar da área de transferência, copiar como
/// Base64 e converter de formato. Chamadas pelo menu da bandeja e pelo gerenciador de arquivos.
/// </summary>
public static class ImageActions
{
    /// <summary>Acima disto o Base64 pede confirmação (texto enorme trava muitos editores ao colar).</summary>
    private const long LargeBase64Bytes = 10L * 1024 * 1024;

    // ───────────── Editar ─────────────

    /// <summary>Abre o arquivo no editor de imagem.</summary>
    public static async Task EditAsync(string path)
    {
        if (!File.Exists(path))
        {
            SystemIntegration.Notify("Imagem não encontrada", path);
            return;
        }
        using var bitmap = await ImageIO.LoadAsync(path);
        if (bitmap is null)
        {
            SystemIntegration.Notify("Não foi possível abrir a imagem", Path.GetFileName(path));
            return;
        }
        OpenEditor(ImageIO.ToScreenImage(bitmap), path);
    }

    /// <summary>Escolhe uma imagem no disco e abre no editor.</summary>
    public static async Task PickAndEditAsync()
    {
        var path = await WithHostAsync(async host =>
        {
            var folder = AppSettings.Current.SaveFolder;
            var start = Directory.Exists(folder) ? await host.StorageProvider.TryGetFolderFromPathAsync(new Uri(folder)) : null;
            var files = await host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Escolha a imagem para editar",
                SuggestedStartLocation = start,
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Imagens") { Patterns = [.. ImageIO.InputExtensions.Select(e => "*" + e)] }],
            });
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        });
        if (!string.IsNullOrEmpty(path))
            await EditAsync(path);
    }

    /// <summary>Abre no editor a imagem copiada (ou o arquivo de imagem copiado no gerenciador de arquivos).</summary>
    public static async Task EditFromClipboardAsync()
    {
        var (image, file) = await WithHostAsync(async host =>
        {
            if (host.Clipboard is not { } clipboard)
                return ((ScreenImage?)null, (string?)null);

            // Arquivo copiado no gerenciador de arquivos
            try
            {
                if (await clipboard.TryGetFileAsync() is { } item && item.TryGetLocalPath() is { } local && ImageIO.IsSupported(local))
                    return (null, local);
            }
            catch { /* formato não suportado nesta plataforma */ }

            // Imagem copiada (print, navegador, editor de imagens…)
            try
            {
                using var copied = await clipboard.TryGetBitmapAsync();
                if (copied is not null)
                {
                    using var ms = new MemoryStream();
                    copied.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    using var decoded = ImageIO.Decode(ms.ToArray());
                    if (decoded is not null)
                        return (ImageIO.ToScreenImage(decoded), null);
                }
            }
            catch { /* conteúdo que não é imagem */ }
            return (null, null);
        });

        if (file is not null)
            await EditAsync(file);
        else if (image is not null)
            OpenEditor(image, null);
        else
            SystemIntegration.Notify("Nada para colar", "Copie uma imagem (ou um arquivo de imagem) e tente de novo");
    }

    private static void OpenEditor(ScreenImage image, string? sourcePath)
    {
        var (monitor, scaling) = ScreenAtPointer();
        var editor = new EditorWindow(image, monitor, scaling, sourcePath, fitToWindow: true);
        editor.Show();
        editor.Activate();
    }

    // ───────────── Base64 ─────────────

    /// <summary>Copia a imagem como data URI (data:image/png;base64,…), pronto para HTML/CSS.</summary>
    public static async Task CopyBase64Async(string path)
    {
        if (!File.Exists(path))
        {
            SystemIntegration.Notify("Imagem não encontrada", path);
            return;
        }

        var size = new FileInfo(path).Length;
        if (size > LargeBase64Bytes &&
            !await ConfirmWindow.AskAsync("Imagem grande",
                $"{Path.GetFileName(path)} tem {FormatSize(size)}. O texto em Base64 terá cerca de {FormatSize(size * 4 / 3)} " +
                "e pode deixar lento o programa onde for colado. Copiar mesmo assim?", "Copiar"))
            return;

        string text;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            text = await Task.Run(() => $"data:{ImageIO.MimeOf(path)};base64,{Convert.ToBase64String(bytes)}");
        }
        catch (Exception ex)
        {
            SystemIntegration.Notify("Não foi possível ler a imagem", ex.Message);
            return;
        }

        var copied = await WithHostAsync(async host =>
        {
            if (host.Clipboard is null)
                return false;
            await host.Clipboard.SetTextAsync(text);
            return true;
        });
        if (copied)
            SystemIntegration.Notify("Base64 copiado", $"{Path.GetFileName(path)} · {FormatSize(text.Length)}");
    }

    // ───────────── Converter ─────────────

    /// <summary>
    /// Converte cada arquivo para <paramref name="format"/>, como cópia ao lado do original.
    /// Devolve os arquivos gerados e as falhas (nome: erro).
    /// </summary>
    public static async Task<(List<string> Created, List<string> Failed)> ConvertAsync(IReadOnlyList<string> paths,
        ImageFormat format, CancellationToken cancel = default)
    {
        var created = new List<string>();
        var failed = new List<string>();
        foreach (var path in paths)
        {
            cancel.ThrowIfCancellationRequested();
            using var bitmap = await ImageIO.LoadAsync(path, cancel);
            if (bitmap is null)
            {
                failed.Add($"{Path.GetFileName(path)}: não foi possível ler");
                continue;
            }
            var output = ImageIO.UniquePath(Path.ChangeExtension(path, format.Extension));
            var error = await ImageIO.SaveAsync(bitmap, output, format, AppSettings.Current.ImageQuality, cancel);
            if (error is null)
                created.Add(output);
            else
            {
                failed.Add($"{Path.GetFileName(path)}: {error}");
                try { if (File.Exists(output)) File.Delete(output); } catch { /* parcial */ }
            }
        }
        return (created, failed);
    }

    /// <summary>Avisa o resultado da conversão.</summary>
    public static void NotifyConverted(ImageFormat format, List<string> created, List<string> failed)
    {
        if (created.Count == 1 && failed.Count == 0)
            SystemIntegration.Notify($"Convertida para {format.Label}", Path.GetFileName(created[0]),
                imagePath: format.NeedsFfmpeg ? null : created[0], revealPath: created[0]);
        else if (failed.Count == 0)
            SystemIntegration.Notify($"{created.Count} imagens convertidas para {format.Label}",
                Path.GetDirectoryName(created[0]) ?? "", revealPath: created[0]);
        else
            SystemIntegration.Notify(created.Count > 0 ? $"{created.Count} convertidas, {failed.Count} com erro" : "A conversão falhou",
                string.Join("\n", failed.Take(3)), revealPath: created.FirstOrDefault());
    }

    // ───────────── Utilidades ─────────────

    /// <summary>Monitor onde está o mouse (área em pixels e escala).</summary>
    public static (PixelRect Bounds, double Scaling) ScreenAtPointer()
    {
        var pointer = PointerInput.GetPointer();
        var probe = new Window();
        var screen = probe.Screens.ScreenFromPoint(pointer) ?? probe.Screens.Primary;
        return (screen?.Bounds ?? new PixelRect(0, 0, 1920, 1080), screen?.Scaling ?? 1);
    }

    /// <summary>
    /// Área de transferência e seletor de arquivos precisam de uma janela; o app vive na bandeja,
    /// então usa uma invisível só durante a operação.
    /// </summary>
    private static async Task<T> WithHostAsync<T>(Func<TopLevel, Task<T>> action)
    {
        var host = new Window
        {
            Width = 1, Height = 1, ShowInTaskbar = false, Opacity = 0,
            WindowDecorations = WindowDecorations.None, WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        host.Show();
        try
        {
            return await action(host);
        }
        finally
        {
            host.Close();
        }
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes / (1024.0 * 1024):0.0} MB",
    };
}
