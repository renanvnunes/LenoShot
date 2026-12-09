using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LenoShot.Controls;
using LenoShot.Services;

namespace LenoShot.History;

/// <summary>Últimas capturas salvas na pasta configurada: copiar, editar, abrir a pasta ou excluir.</summary>
public sealed class HistoryWindow : ChromeWindow
{
    private const int MaxItems = 60;

    private readonly WrapPanel _grid = new() { Margin = new Thickness(14, 0, 14, 14) };
    private readonly TextBlock _empty = new()
    {
        Text = "Nenhuma captura salva ainda",
        FontSize = 13,
        Foreground = new SolidColorBrush(Color.Parse("#8E8E93")),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 60),
        IsVisible = false,
    };
    private readonly CancellationTokenSource _cancel = new();

    public HistoryWindow()
    {
        Title = "Histórico de capturas";
        Width = 640;
        Height = 520;
        MinWidth = 380;
        MinHeight = 300;
        ShowMaximizeButton = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = AppIcon.Create();

        Content = new ScrollViewer
        {
            Content = new StackPanel { Children = { _empty, _grid } },
        };
        Opened += (_, _) => Reload();
        Closed += (_, _) => _cancel.Cancel();
    }

    private void Reload()
    {
        _grid.Children.Clear();
        var files = RecentFiles();
        _empty.IsVisible = files.Count == 0;
        foreach (var file in files)
            _grid.Children.Add(CreateCard(file));
    }

    private static List<string> RecentFiles()
    {
        try
        {
            var dir = AppSettings.Current.SaveFolder;
            if (!Directory.Exists(dir))
                return [];
            return new DirectoryInfo(dir).EnumerateFiles()
                .Where(f => ImageIO.IsSupported(f.FullName))
                .OrderByDescending(f => f.LastWriteTime)
                .Take(MaxItems)
                .Select(f => f.FullName)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private Control CreateCard(string path)
    {
        var thumb = new Image { Stretch = Stretch.UniformToFill, Width = 180, Height = 112 };
        _ = LoadThumbnailAsync(thumb, path);

        var date = new TextBlock
        {
            Text = File.GetLastWriteTime(path).ToString("dd/MM/yyyy HH:mm"),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#8E8E93")),
            Margin = new Thickness(2, 6, 2, 4),
        };

        var card = new Border
        {
            Width = 180,
            Margin = new Thickness(6),
            Child = null,
        };

        var copy = SmallButton("Copiar", async () =>
        {
            await CaptureOutput.CopyAsync(this, new Bitmap(path));
        });
        var edit = SmallButton("Editar", () => ImageActions.EditAsync(path));
        var folder = SmallButton("Pasta", () => SystemIntegration.RevealInFolderAsync(path));
        var delete = SmallButton("Excluir", async () =>
        {
            if (!await ConfirmWindow.AskAsync("Excluir captura", $"{Path.GetFileName(path)} será apagada do disco.", "Excluir"))
                return;
            try { File.Delete(path); } catch (Exception ex) { Console.Error.WriteLine($"[LenoShot] {ex.Message}"); return; }
            _grid.Children.Remove(card);
            _empty.IsVisible = _grid.Children.Count == 0;
        });

        card.Child = new StackPanel
        {
            Children =
            {
                new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = new SolidColorBrush(Color.Parse("#141416")), Child = thumb },
                date,
                new WrapPanel { Children = { copy, edit, folder, delete } },
            },
        };
        return card;
    }

    private static Button SmallButton(string text, Func<Task> click)
    {
        var button = new Button
        {
            Content = text,
            Classes = { "pill" },
            MinWidth = 0,
            Height = 26,
            FontSize = 11,
            Padding = new Thickness(8, 0),
            Margin = new Thickness(0, 0, 4, 4),
        };
        button.Click += async (_, _) => await click();
        return button;
    }

    private async Task LoadThumbnailAsync(Image target, string path)
    {
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                return Bitmap.DecodeToWidth(stream, 360);
            }, _cancel.Token);
            await Dispatcher.UIThread.InvokeAsync(() => target.Source = bitmap);
        }
        catch
        {
            // formato que o Avalonia não decodifica (ex.: HEIC): fica sem miniatura
        }
    }
}
