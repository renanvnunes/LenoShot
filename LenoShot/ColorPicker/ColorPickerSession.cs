using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using LenoShot.Capture;
using LenoShot.Services;

namespace LenoShot.ColorPicker;

/// <summary>
/// Conta-gotas: congela a tela e mostra uma lupa de pixels no lugar do cursor, com a cor no formato
/// escolhido. Clique copia a cor; Tab troca o formato (HEX/RGB/HSL); roda do mouse muda o zoom;
/// setas movem 1 pixel; Esc ou botão direito cancelam.
/// </summary>
public sealed class ColorPickerSession
{
    private readonly List<ColorPickerWindow> _windows = [];
    private bool _ended;

    public event EventHandler? Ended;

    public static ColorPickerSession? Start()
    {
        var full = ScreenCapture.CaptureAll(out var pointer, out var origin);
        if (full is null)
            return null;

        var fullRect = new PixelRect(origin, new PixelSize(full.Width, full.Height));
        var probe = new Window();
        var screens = probe.Screens.All;
        var session = new ColorPickerSession();

        var monitors = screens.Count > 0 ? screens.Select(s => (s.Bounds, s.Scaling)) : [(fullRect, 1.0)];
        foreach (var (bounds, scaling) in monitors)
        {
            var clipped = bounds.Intersect(fullRect);
            if (clipped.Width <= 0 || clipped.Height <= 0)
                continue;

            var window = new ColorPickerWindow(session, full, origin, clipped, scaling);
            if (clipped.Contains(pointer))
                session._windows.Insert(0, window);
            else
                session._windows.Add(window);
        }
        return session._windows.Count > 0 ? session : null;
    }

    public void Show()
    {
        for (var i = _windows.Count - 1; i >= 0; i--)
            _windows[i].Show();
    }

    public void End()
    {
        if (_ended)
            return;
        _ended = true;
        foreach (var window in _windows)
            window.Close();
        Ended?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Atualiza o formato mostrado em todos os monitores.</summary>
    internal void FormatChanged()
    {
        foreach (var window in _windows)
            window.Refresh();
    }
}

internal sealed class ColorPickerWindow : Window
{
    private readonly ColorPickerSession _session;
    private readonly PixelRect _bounds;
    private readonly bool _overrideRedirect;
    private readonly PickerView _view;

    public ColorPickerWindow(ColorPickerSession session, ScreenImage full, PixelPoint origin, PixelRect bounds, double scaling)
    {
        _session = session;
        _bounds = bounds;

        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = new Cursor(StandardCursorType.None);
        Title = "LenoShot — conta-gotas";
        Position = bounds.Position;
        Width = bounds.Width / scaling;
        Height = bounds.Height / scaling;

        var offset = new PixelPoint(bounds.X - origin.X, bounds.Y - origin.Y);
        _view = new PickerView(full, offset, bounds, scaling) { Width = Width, Height = Height };
        _view.Picked += async (_, text) => await PickAsync(text);
        _view.Cancelled += (_, _) => _session.End();
        _view.FormatChanged += (_, _) => _session.FormatChanged();
        Content = _view;

        if (TryGetPlatformHandle() is { } pre)
        {
            PlatformWindow.SetOverrideRedirect(pre.Handle);
            _overrideRedirect = true;
        }
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle() is { } handle)
            {
                if (_overrideRedirect)
                {
                    PlatformWindow.MoveResize(handle.Handle, _bounds);
                    PlatformWindow.FocusInput(handle.Handle);
                }
                else
                    PlatformWindow.MakeFullscreenOn(handle.Handle, _bounds);
            }
            else
                WindowState = WindowState.FullScreen;
            Activate();
            _view.Focus();
        };
        Closed += (_, _) => _session.End();
    }

    public void Refresh() => _view.InvalidateVisual();

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        if (!IsActive)
            Activate();
        _view.Focus();
    }

    private async Task PickAsync((Color Color, string Text) picked)
    {
        if (Clipboard is not null)
            await Clipboard.SetTextAsync(picked.Text);
        _session.End();

        // Aviso próprio do app (no visual do LenoShot, com a cor ao lado), em vez da notificação do
        // sistema: é o único retorno de que a cor foi copiada, então não depende de configuração do GNOME.
        await Task.Delay(150); // deixa as janelas em tela cheia sumirem primeiro
        Controls.ToastWindow.Show("Cor copiada", picked.Text, Swatch(picked.Color));
    }

    /// <summary>Quadradinho da cor (PNG pequeno) para a notificação mostrar a cor copiada.</summary>
    private static string? Swatch(Color color)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"lenoshot-cor-{color.R:X2}{color.G:X2}{color.B:X2}.png");
            if (File.Exists(path))
                return path;
            using var bitmap = new RenderTargetBitmap(new PixelSize(96, 96), new Vector(96, 96));
            using (var context = bitmap.CreateDrawingContext())
            {
                context.DrawRectangle(new SolidColorBrush(color), new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 3),
                    new RoundedRect(new Rect(4, 4, 88, 88), 18));
            }
            bitmap.Save(path);
            return path;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>A tela congelada com a lupa de pixels no lugar do cursor.</summary>
internal sealed class PickerView : Control
{
    private static readonly int[] Zooms = [9, 13, 17, 23]; // células por lado (ímpar: o pixel do meio é o escolhido)
    private const double Cell = 10;

    private readonly ScreenImage _full;
    private readonly PixelPoint _offset; // canto do monitor dentro da imagem inteira
    private readonly PixelRect _bounds;
    private readonly double _scaling;
    private readonly Bitmap _bitmap;
    private int _zoomIndex = 1;
    private Point _pos;      // em DIPs, dentro da janela
    private bool _inside;

    public event EventHandler<(Color Color, string Text)>? Picked;
    public event EventHandler? Cancelled;
    public event EventHandler? FormatChanged;

    public PickerView(ScreenImage full, PixelPoint offset, PixelRect bounds, double scaling)
    {
        _full = full;
        _offset = offset;
        _bounds = bounds;
        _scaling = scaling;
        _bitmap = full.Crop(new PixelRect(offset.X, offset.Y, bounds.Width, bounds.Height));
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.None);
    }

    private int Format
    {
        get => Math.Clamp(AppSettings.Current.ColorFormat, 0, ColorFormat.Names.Length - 1);
        set
        {
            AppSettings.Current.ColorFormat = value % ColorFormat.Names.Length;
            AppSettings.Current.Save();
            FormatChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Pixel sob o cursor, em coordenadas da imagem inteira.</summary>
    private PixelPoint ImagePixel => new(_offset.X + (int)(_pos.X * _scaling), _offset.Y + (int)(_pos.Y * _scaling));

    private Color? ColorAt(int x, int y)
    {
        if (x < 0 || y < 0 || x >= _full.Width || y >= _full.Height)
            return null;
        var i = y * _full.Stride + x * 4;
        return Color.FromRgb(_full.Pixels[i + 2], _full.Pixels[i + 1], _full.Pixels[i]);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pos = e.GetPosition(this);
        _inside = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _inside = false;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this).Properties;
        if (point.IsRightButtonPressed)
        {
            Cancelled?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (!point.IsLeftButtonPressed)
            return;
        _pos = e.GetPosition(this);
        var p = ImagePixel;
        if (ColorAt(p.X, p.Y) is { } color)
            Picked?.Invoke(this, (color, ColorFormat.Format(color, Format)));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _zoomIndex = Math.Clamp(_zoomIndex + (e.Delta.Y > 0 ? 1 : -1), 0, Zooms.Length - 1);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Escape:
                Cancelled?.Invoke(this, EventArgs.Empty);
                break;
            case Key.Tab:
                Format++;
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down:
                var dx = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0;
                var dy = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
                var now = PointerInput.GetPointer();
                PointerInput.MovePointer(new PixelPoint(now.X + dx, now.Y + dy));
                break;
            case Key.Enter or Key.Space:
                var p = ImagePixel;
                if (_inside && ColorAt(p.X, p.Y) is { } color)
                    Picked?.Invoke(this, (color, ColorFormat.Format(color, Format)));
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        context.DrawImage(_bitmap, new Rect(0, 0, Bounds.Width, Bounds.Height));
        if (!_inside)
            return;

        var n = Zooms[_zoomIndex];
        var half = n / 2;
        var size = n * Cell;
        var radius = size / 2;
        var center = _pos;
        var origin = new Point(center.X - radius, center.Y - radius);
        var p = ImagePixel;

        // Sombra e corpo da lupa
        context.DrawEllipse(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), null, new Point(center.X, center.Y + 4), radius + 3, radius + 3);
        using (context.PushClip(new RoundedRect(new Rect(origin, new Size(size, size)), radius)))
        {
            for (var cy = 0; cy < n; cy++)
                for (var cx = 0; cx < n; cx++)
                {
                    var color = ColorAt(p.X + cx - half, p.Y + cy - half) ?? Color.FromRgb(36, 36, 40);
                    context.DrawRectangle(new SolidColorBrush(color), null,
                        new Rect(origin.X + cx * Cell, origin.Y + cy * Cell, Cell + 0.5, Cell + 0.5));
                }

            // Grade fina entre os pixels
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(34, 0, 0, 0)), 1);
            for (var i = 1; i < n; i++)
            {
                context.DrawLine(grid, new Point(origin.X + i * Cell, origin.Y), new Point(origin.X + i * Cell, origin.Y + size));
                context.DrawLine(grid, new Point(origin.X, origin.Y + i * Cell), new Point(origin.X + size, origin.Y + i * Cell));
            }
        }

        // Pixel escolhido: moldura dupla, legível sobre qualquer cor
        var target = new Rect(origin.X + half * Cell, origin.Y + half * Cell, Cell, Cell);
        context.DrawRectangle(null, new Pen(Brushes.Black, 2.5), target.Inflate(1));
        context.DrawRectangle(null, new Pen(Brushes.White, 1.5), target.Inflate(1));

        // Aro da lupa
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(230, 20, 20, 22)), 5), center, radius, radius);
        context.DrawEllipse(null, new Pen(Brushes.White, 2), center, radius - 1, radius - 1);

        // Etiqueta com a cor
        if (ColorAt(p.X, p.Y) is not { } picked)
            return;
        var text = ColorFormat.Format(picked, Format);
        var label = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Typeface.Default, 13, new SolidColorBrush(Color.Parse("#E3E3E8")));
        var tag = new FormattedText(ColorFormat.Names[Format] + "  ·  Tab troca", System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Typeface.Default, 10.5, new SolidColorBrush(Color.Parse("#8E8E93")));
        var width = Math.Max(label.Width + 40, tag.Width + 20);
        var height = 46.0;
        var x = Math.Clamp(center.X - width / 2, 6, Math.Max(6, Bounds.Width - width - 6));
        var y = center.Y + radius + 12;
        if (y + height > Bounds.Height - 6)
            y = center.Y - radius - 12 - height;

        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(235, 20, 20, 22)), new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1),
            new RoundedRect(new Rect(x, y, width, height), 12));
        context.DrawEllipse(new SolidColorBrush(picked), new Pen(Brushes.White, 1.5), new Point(x + 20, y + 17), 7, 7);
        context.DrawText(label, new Point(x + 34, y + 9));
        context.DrawText(tag, new Point(x + 12, y + 28));
    }
}
