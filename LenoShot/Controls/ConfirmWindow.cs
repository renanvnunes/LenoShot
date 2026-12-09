using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace LenoShot.Controls;

/// <summary>Pergunta simples de sim/não no visual do app (sem janela dona: o app vive na bandeja).</summary>
public sealed class ConfirmWindow : ChromeWindow
{
    private readonly TaskCompletionSource<bool> _result = new();

    private ConfirmWindow(string title, string message, string confirm)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowMaximizeButton = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Icon = Services.AppIcon.Create();

        var ok = new Button { Content = confirm, Classes = { "pill", "primary" }, IsDefault = true };
        var cancel = new Button { Content = "Cancelar", Classes = { "pill" }, IsCancel = true };
        ok.Click += (_, _) => Finish(true);
        cancel.Click += (_, _) => Finish(false);

        Content = new StackPanel
        {
            Margin = new Thickness(20, 4, 20, 18),
            Spacing = 18,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = new SolidColorBrush(Color.Parse("#C7C7CC")) },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, ok },
                },
            },
        };
        Closed += (_, _) => _result.TrySetResult(false);
    }

    private void Finish(bool value)
    {
        _result.TrySetResult(value);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
            Finish(false);
    }

    public static Task<bool> AskAsync(string title, string message, string confirm = "Continuar")
    {
        var window = new ConfirmWindow(title, message, confirm);
        window.Show();
        window.Activate();
        return window._result.Task;
    }
}
