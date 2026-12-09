using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using LenoShot.Scroll;

namespace LenoShot.Overlay;

/// <summary>
/// Captura fixada na tela: janela sem moldura, sempre por cima, que aparece onde a área foi
/// capturada. Arrastar move; roda do mouse muda o tamanho; Esc, duplo clique ou botão direito fecham.
/// </summary>
public sealed class PinWindow : FloatingWindow
{
    private const double MinSide = 60;

    private readonly Bitmap _bitmap;
    private readonly double _scaling;
    private readonly double _aspect;
    private PixelRect _rect;

    public PinWindow(Bitmap bitmap, PixelRect rect, double scaling) : base(asNotification: false)
    {
        _bitmap = bitmap;
        _scaling = scaling;
        _rect = rect;
        _aspect = (double)rect.Width / Math.Max(1, rect.Height);

        Title = "LenoShot — captura fixada";
        Background = Brushes.Transparent;
        Content = new Border
        {
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            BorderThickness = new Thickness(4),
            BorderBrush = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
            Child = new Image { Source = bitmap, Stretch = Stretch.Fill },
        };
        Cursor = new Cursor(StandardCursorType.SizeAll);
        Closed += (_, _) => _bitmap.Dispose();
    }

    public void Pin()
    {
        PlaceAt(_rect, _scaling);
        Show();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed || e.ClickCount == 2)
            Close();
        else if (point.Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var current = ActualRect() ?? _rect;
        var factor = e.Delta.Y > 0 ? 1.08 : 1 / 1.08;
        var width = Math.Max(MinSide * _scaling, current.Width * factor);
        var height = width / _aspect;
        // Cresce e encolhe em torno do centro, para a imagem não "andar"
        _rect = new PixelRect(
            (int)(current.Center.X - width / 2), (int)(current.Center.Y - height / 2),
            (int)width, Math.Max(1, (int)height));
        PlaceAt(_rect, _scaling);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
            Close();
    }
}
