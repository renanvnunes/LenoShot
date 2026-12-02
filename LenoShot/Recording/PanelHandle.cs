using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LenoShot.Capture;
using LenoShot.Scroll;
using LenoShot.Services;

namespace LenoShot.Recording;

/// <summary>
/// Bolinha discreta que substitui o painel quando ele ficaria sobre a área gravada (tela toda num
/// monitor só). Clique abre e fecha o painel; arrastar muda a bolinha de lugar. Pode aparecer no vídeo.
/// </summary>
public sealed class PanelHandle : FloatingWindow
{
    private const int Size = 32;
    private readonly double _scaling;
    private readonly PixelRect _monitor;
    private bool _pressed;
    private bool _moved;
    private PixelPoint _pointerStart;
    private PixelPoint _windowStart;

    /// <summary>Clique simples (sem arrastar).</summary>
    public event EventHandler? Clicked;

    /// <summary>Foi arrastada para um novo lugar (depois de soltar).</summary>
    public event EventHandler<PixelRect>? Moved;

    public PanelHandle(PixelRect monitor, double scaling)
    {
        _monitor = monitor;
        _scaling = scaling;
        Title = "LenoShot — painel";
        // Janela opaca recortada em círculo: aparece em qualquer ambiente (com ou sem compositor)
        Background = new SolidColorBrush(Color.Parse("#141416"));
        ShowActivated = false;
        UseOverrideRedirect();
        // Anel na cor de destaque, miolo escuro e um ponto vermelho de gravação
        Content = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#141416")),
            CornerRadius = new CornerRadius(Size),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Avalonia.Controls.Shapes.Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = new SolidColorBrush(Color.Parse("#FF453A")),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            },
        };
        ToolTip.SetTip(this, "Painel de gravação (clique para abrir/fechar, arraste para mover)");
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle() is { } h)
                PlatformWindow.SetShape(h.Handle, SizePx, SizePx, circle: true, 0);
        };

        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            _pressed = true;
            _moved = false;
            _pointerStart = PointerInput.GetPointer();
            _windowStart = CurrentRect.Position;
            e.Pointer.Capture(this);
        });
        AddHandler(PointerMovedEvent, (_, _) =>
        {
            if (!_pressed)
                return;
            var delta = PointerInput.GetPointer() - _pointerStart;
            if (!_moved && Math.Abs(delta.X) + Math.Abs(delta.Y) < 5)
                return;
            _moved = true;
            // Limita ao monitor onde o ponteiro está agora: a bolinha pode passar de um monitor para outro
            var pointer = PointerInput.GetPointer();
            var m = Screens.ScreenFromPoint(pointer)?.Bounds ?? _monitor;
            MoveTo(new PixelPoint(
                Math.Clamp(_windowStart.X + delta.X, m.X, m.Right - SizePx),
                Math.Clamp(_windowStart.Y + delta.Y, m.Y, m.Bottom - SizePx)));
        });
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!_pressed)
                return;
            _pressed = false;
            e.Pointer.Capture(null);
            if (!_moved)
                Clicked?.Invoke(this, EventArgs.Empty);
            else
                Moved?.Invoke(this, CurrentRect);
        });
    }

    private int SizePx => (int)(Size * _scaling);

    public void PlaceNear(PixelPoint position) =>
        PlaceAt(new PixelRect(position.X, position.Y, SizePx, SizePx), _scaling);
}
