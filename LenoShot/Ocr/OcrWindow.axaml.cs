using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using LenoShot.Controls;
using LenoShot.Services;
using LenoShot.Services.Ocr;

namespace LenoShot.Ocr;

/// <summary>Mostra o texto extraído de um recorte da tela, para editar e copiar.</summary>
public partial class OcrWindow : ChromeWindow
{
    private readonly CancellationTokenSource _cancel = new();

    public OcrWindow()
    {
        InitializeComponent();
        Icon = AppIcon.Create();
        CloseButton.Click += (_, _) => Close();
        CopyButton.Click += async (_, _) => await CopyAsync();
        ResultBox.TextChanged += (_, _) => UpdateState();
        Closed += (_, _) =>
        {
            _cancel.Cancel();
            _cancel.Dispose();
        };
    }

    /// <summary>Abre a janela já mostrando "extraindo…" e preenche quando o OCR termina.</summary>
    public static void Open(IOcrEngine engine, GrayImage image)
    {
        var window = new OcrWindow();
        window.Show();
        _ = window.RunAsync(engine, image);
    }

    private async Task RunAsync(IOcrEngine engine, GrayImage image)
    {
        if (!engine.IsAvailable)
        {
            ShowStatus(engine.InstallHint, busy: false);
            return;
        }

        var result = await Task.Run(() => engine.RecognizeAsync(image, _cancel.Token));
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!IsVisible)
                return;
            if (result.Error is { } error)
                ShowStatus(error == "Cancelado" ? "Cancelado" : $"Não foi possível extrair o texto: {error}", busy: false);
            else if (string.IsNullOrWhiteSpace(result.Text))
                ShowStatus("Nenhum texto encontrado nessa área", busy: false);
            else
            {
                StatusPanel.IsVisible = false;
                ResultBox.IsVisible = true;
                ResultBox.Text = result.Text;
                ResultBox.Focus();
                ResultBox.SelectAll();
            }
        });
    }

    private void ShowStatus(string text, bool busy)
    {
        StatusText.Text = text;
        Spinner.IsVisible = busy;
        StatusPanel.IsVisible = true;
        ResultBox.IsVisible = false;
        UpdateState();
    }

    private void UpdateState()
    {
        var text = ResultBox.IsVisible ? ResultBox.Text : null;
        CopyButton.IsEnabled = !string.IsNullOrEmpty(text);
        CountText.Text = string.IsNullOrEmpty(text) ? "" : $"{text.Length} caracteres";
    }

    private async Task CopyAsync()
    {
        var text = ResultBox.SelectionStart != ResultBox.SelectionEnd ? ResultBox.SelectedText : ResultBox.Text;
        if (string.IsNullOrEmpty(text) || Clipboard is null)
            return;
        await Clipboard.SetTextAsync(text);
        CopyButton.Content = "Copiado ✓";
        await Task.Delay(1400);
        CopyButton.Content = "Copiar texto";
    }
}
