using Avalonia;
using Avalonia.Input;
using LenoShot.Capture;
using LenoShot.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using LenoShot.Services;

namespace LenoShot.Editor;

/// <summary>
/// Editor de imagem com a mesma barra de ferramentas de anotação da captura normal. Usado pela
/// captura com rolagem (imagem longa numa área rolável) e para editar qualquer imagem aberta
/// do disco ou colada (ajustada à janela, salva em resolução cheia).
/// </summary>
public partial class EditorWindow : ChromeWindow
{
    private readonly string? _sourcePath;

    public EditorWindow() : this(new ScreenImage(1, 1, new byte[4]), new PixelRect(0, 0, 800, 600), 1) { }

    /// <param name="sourcePath">Arquivo de origem: "Salvar" grava nele; "Salvar como cópia…" pergunta onde.</param>
    /// <param name="fitToWindow">Reduz a exibição para a imagem inteira caber na janela.</param>
    public EditorWindow(ScreenImage image, PixelRect monitor, double scaling, string? sourcePath = null, bool fitToWindow = false)
    {
        InitializeComponent();
        Icon = AppIcon.Create();
        _sourcePath = sourcePath;

        // Pixels da imagem por unidade lógica. Ajustada à janela, uma foto grande aparece inteira
        // (as anotações são desenhadas na escala da tela e saem proporcionais na resolução cheia).
        var pixelScale = scaling;
        if (fitToWindow)
        {
            var maxWidth = monitor.Width * 0.9 / scaling - 80;
            var maxHeight = (monitor.Height - 90 * scaling) / scaling - 150;
            pixelScale = Math.Max(scaling, Math.Max(image.Width / Math.Max(200, maxWidth), image.Height / Math.Max(200, maxHeight)));
        }

        Canvas.EditorMode = true;
        Canvas.Source = image;
        Canvas.Image = image.ToBitmap();
        Canvas.PixelScale = pixelScale;
        Canvas.Width = image.Width / pixelScale;
        Canvas.Height = image.Height / pixelScale;
        Canvas.Cursor = new Cursor(StandardCursorType.Arrow);
        Canvas.SelectAll();

        Title = sourcePath is not null ? $"Editar imagem · {Path.GetFileName(sourcePath)}"
            : fitToWindow ? "Editar imagem colada" : Title;
        var zoom = scaling / pixelScale;
        var zoomText = zoom < 0.995 ? $"  ·  {zoom * 100:0}%" : "";
        SizeText.Text = $"{image.Width} × {image.Height} px{zoomText}";
        // Recortada: mostra o tamanho que será salvo
        Canvas.CropChanged += (_, _) => SizeText.Text = Canvas.IsCropped && Canvas.SelectionInPixels is { } px
            ? $"{px.Width} × {px.Height} px (recortada de {image.Width} × {image.Height}){zoomText}"
            : $"{image.Width} × {image.Height} px{zoomText}";

        Toolbar.Attach(Canvas);
        Toolbar.ShowScrollButton = false;
        Toolbar.ShowCropButton = true;
        if (sourcePath is not null)
            Toolbar.UseSaveMenu("Salvar no arquivo atual", "Salvar como cópia…");
        else
            Toolbar.UseSaveMenu("Salvar na pasta de capturas", "Salvar como…");
        Toolbar.CopyRequested += async (_, _) => await CopyAsync();
        Toolbar.SaveRequested += async (_, _) => await SaveAsync();
        Toolbar.SaveAsRequested += async (_, _) => await SaveAsAsync();
        Toolbar.CloseRequested += (_, _) => Close();

        // Abre centralizada no monitor, com a largura da imagem (até 90% da tela). A captura com
        // rolagem usa a altura toda; uma imagem ajustada abre só do tamanho que precisa.
        var shownWidth = image.Width / pixelScale * scaling;
        var shownHeight = image.Height / pixelScale * scaling;
        var width = (int)Math.Clamp(shownWidth + 80 * scaling, 760 * scaling, monitor.Width * 0.9);
        var height = fitToWindow
            ? (int)Math.Clamp(shownHeight + 150 * scaling, 480 * scaling, monitor.Height - 90 * scaling)
            : (int)(monitor.Height - 90 * scaling);
        var rect = new PixelRect(
            monitor.X + (monitor.Width - width) / 2, monitor.Y + (monitor.Height - height) / 2, width, height);
        Width = width / scaling;
        Height = height / scaling;
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle() is { } handle)
                PlatformWindow.MoveResize(handle.Handle, rect);
            Canvas.Focus();
        };
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (Toolbar.HandleTextInput(e))
            e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Toolbar.HandleKey(e))
            e.Handled = true;
    }

    private async Task CopyAsync()
    {
        var bitmap = Canvas.RenderSelection();
        if (bitmap is null)
            return;
        await CaptureOutput.CopyAsync(this, bitmap);
        Close();
    }

    /// <summary>
    /// Salvar: imagem aberta do disco grava por cima do próprio arquivo, no mesmo formato. Se o
    /// formato não puder ser gravado aqui (ex.: HEIC), pergunta onde salvar. Captura ou imagem
    /// colada vai para a pasta de capturas, como antes.
    /// </summary>
    private async Task SaveAsync()
    {
        if (_sourcePath is null)
        {
            using var bitmap = Canvas.RenderSelection();
            if (bitmap is null)
                return;
            await CaptureOutput.SaveAsync(bitmap);
            Close();
            return;
        }

        if (ImageFormat.FromPath(_sourcePath) is not { } format || !await ImageIO.CanWriteAsync(format))
        {
            SystemIntegration.Notify("Não dá para gravar neste formato",
                $"{Path.GetExtension(_sourcePath).TrimStart('.').ToUpperInvariant()} não pode ser gravado; escolha onde salvar a cópia");
            await SaveAsAsync();
            return;
        }
        if (await WriteAsync(_sourcePath, format))
            Close();
    }

    /// <summary>Salvar como: o usuário escolhe pasta, nome e formato (pela extensão).</summary>
    private async Task SaveAsAsync()
    {
        var formats = new List<ImageFormat>();
        foreach (var f in ImageFormat.All)
            if (await ImageIO.CanWriteAsync(f))
                formats.Add(f);

        var current = _sourcePath is not null ? ImageFormat.FromPath(_sourcePath) : null;
        var preferred = current is not null && formats.Contains(current) ? current : ImageFormat.Png;
        // O formato sugerido primeiro: alguns seletores usam o primeiro filtro como padrão
        formats.Remove(preferred);
        formats.Insert(0, preferred);

        var name = _sourcePath is not null
            ? $"{Path.GetFileNameWithoutExtension(_sourcePath)}-editada{preferred.Extension}"
            : $"LenoShot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}{preferred.Extension}";
        var folder = Path.GetDirectoryName(_sourcePath) is { Length: > 0 } dir && Directory.Exists(dir) ? dir : AppSettings.Current.SaveFolder;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = _sourcePath is not null ? "Salvar como cópia" : "Salvar imagem como",
            SuggestedFileName = name,
            SuggestedStartLocation = Directory.Exists(folder) ? await StorageProvider.TryGetFolderFromPathAsync(new Uri(folder)) : null,
            DefaultExtension = preferred.Extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = [.. formats.Select(f => new FilePickerFileType($"{f.Label} ({f.Extension})")
            {
                Patterns = f == ImageFormat.Jpeg ? ["*.jpg", "*.jpeg"] : f == ImageFormat.Tiff ? ["*.tiff", "*.tif"] : [$"*{f.Extension}"],
            })],
        });
        if (file?.TryGetLocalPath() is not { } path)
            return; // cancelou

        // O formato vem da extensão; sem extensão conhecida, usa o sugerido e acrescenta a extensão
        var format = ImageFormat.FromPath(path);
        if (format is null || !formats.Contains(format))
        {
            format = preferred;
            path += format.Extension;
        }
        if (await WriteAsync(path, format))
            Close();
    }

    /// <summary>
    /// Grava o resultado (recorte + anotações) em <paramref name="output"/>. Escreve num arquivo
    /// temporário na mesma pasta e só então troca: se falhar no meio, o arquivo original fica intacto.
    /// </summary>
    private async Task<bool> WriteAsync(string output, ImageFormat format)
    {
        using var rendered = Canvas.RenderSelection();
        if (rendered is null)
            return false;
        using var ms = new MemoryStream();
        rendered.Save(ms, PngBitmapEncoderOptions.Default);
        using var image = ImageIO.Decode(ms.ToArray());
        if (image is null)
            return false;

        var dir = Path.GetDirectoryName(output) ?? ".";
        var temp = Path.Combine(dir, $".{Path.GetFileNameWithoutExtension(output)}.lenoshot-{Guid.NewGuid():N}{format.Extension}");
        string? error;
        try
        {
            error = await ImageIO.SaveAsync(image, temp, format, AppSettings.Current.ImageQuality);
            if (error is null)
                File.Move(temp, output, overwrite: true);
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* temporário */ }
        }

        if (error is not null)
        {
            SystemIntegration.Notify("Não foi possível salvar a imagem", error);
            return false; // mantém o editor aberto para tentar de novo
        }
        if (AppSettings.Current.NotifyOnSave)
            SystemIntegration.Notify("Imagem salva", output, imagePath: format.NeedsFfmpeg ? null : output, revealPath: output);
        return true;
    }
}
