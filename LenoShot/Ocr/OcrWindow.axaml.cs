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
    private string _original = "";

    public OcrWindow()
    {
        InitializeComponent();
        Icon = AppIcon.Create();
        CloseButton.Click += (_, _) => Close();
        CopyButton.Click += async (_, _) => await CopyAsync();
        DigitsButton.Click += (_, _) => Transform(t => new string(t.Where(char.IsDigit).ToArray()));
        OneLineButton.Click += (_, _) => Transform(t => string.Join(' ', t.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        OriginalButton.Click += (_, _) =>
        {
            ResultBox.Text = _original;
            ResultBox.Focus();
            ResultBox.SelectAll();
        };
        UpperButton.Click += (_, _) => Transform(t => t.ToUpperInvariant());
        LowerButton.Click += (_, _) => Transform(t => t.ToLowerInvariant());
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
                _original = result.Text;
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
        CleanPanel.IsVisible = ResultBox.IsVisible;
        OriginalButton.IsEnabled = ResultBox.Text != _original;
        CountText.Text = string.IsNullOrEmpty(text) ? "" : $"{text.Length} caracteres";
    }

    /// <summary>Aplica a limpeza à seleção, ou ao texto inteiro se nada estiver selecionado.</summary>
    private void Transform(Func<string, string> change)
    {
        var text = ResultBox.Text ?? "";
        var start = Math.Min(ResultBox.SelectionStart, ResultBox.SelectionEnd);
        var end = Math.Max(ResultBox.SelectionStart, ResultBox.SelectionEnd);
        if (end > start)
        {
            var replaced = change(text[start..end]);
            ResultBox.Text = text[..start] + replaced + text[end..];
            ResultBox.SelectionStart = start;
            ResultBox.SelectionEnd = start + replaced.Length;
        }
        else
        {
            ResultBox.Text = change(text);
            ResultBox.SelectAll();
        }
        ResultBox.Focus();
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
