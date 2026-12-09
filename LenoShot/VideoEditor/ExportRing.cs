using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using LenoShot.Services;

namespace LenoShot.VideoEditor;

/// <summary>
/// Anel fino de andamento da exportação. <see cref="Value"/> negativo gira em modo indeterminado
/// (antes do ffmpeg informar o progresso); <see cref="Done"/> completa o anel e mostra um ✓.
/// O arco anda suavemente até o valor novo, sem saltos.
/// </summary>
public sealed class ExportRing : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ExportRing, double>(nameof(Value), -1);

    public static readonly StyledProperty<bool> DoneProperty =
        AvaloniaProperty.Register<ExportRing, bool>(nameof(Done));

    private const double Stroke = 4;
    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#2E2E33"));

    private double _shown;   // valor desenhado (persegue Value)
    private double _spin;    // ângulo do modo indeterminado, em graus
    private TimeSpan? _last;
    private bool _animating;

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool Done
    {
        get => GetValue(DoneProperty);
        set => SetValue(DoneProperty, value);
    }

    /// <summary>Volta ao estado inicial (girando, sem progresso).</summary>
    public void Reset()
    {
        _shown = 0;
        _spin = 0;
        SetCurrentValue(DoneProperty, false);
        SetCurrentValue(ValueProperty, -1d);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == DoneProperty || change.Property == IsVisibleProperty)
            StartAnimation();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        StartAnimation();
    }

    private void StartAnimation()
    {
        if (_animating || !IsVisible)
            return;
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        _animating = true;
        _last = null;
        top.RequestAnimationFrame(Tick);
    }

    private void Tick(TimeSpan now)
    {
        var dt = _last is { } last ? Math.Clamp((now - last).TotalSeconds, 0, 0.1) : 0;
        _last = now;

        var target = Done ? 1 : Math.Max(0, Value);
        var indeterminate = !Done && Value < 0;
        if (indeterminate)
            _spin = (_spin + dt * 300) % 360;
        else
            _shown += (target - _shown) * Math.Min(1, dt * 8);

        InvalidateVisual();

        var settled = !indeterminate && Math.Abs(target - _shown) < 0.001;
        if (settled)
            _shown = target;
        if (settled || !IsVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            _animating = false;
            return;
        }
        top.RequestAnimationFrame(Tick);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= Stroke * 2)
            return;

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = size / 2 - Stroke / 2;
        var accent = new SolidColorBrush(AccentTheme.Color);
        var pen = new Pen(accent, Stroke, lineCap: PenLineCap.Round);

        context.DrawEllipse(null, new Pen(Track, Stroke), center, radius, radius);

        if (!Done && Value < 0)
            DrawArc(context, pen, center, radius, _spin - 90, 90);
        else if (_shown >= 0.999)
            context.DrawEllipse(null, pen, center, radius, radius);
        else if (_shown > 0.002)
            DrawArc(context, pen, center, radius, -90, _shown * 360);

        if (Done && _shown >= 0.999)
        {
            // ✓ centralizado, proporcional ao anel
            var s = radius / 2.4;
            var check = new StreamGeometry();
            using (var g = check.Open())
            {
                g.BeginFigure(new Point(center.X - s, center.Y + s * 0.05), false);
                g.LineTo(new Point(center.X - s * 0.3, center.Y + s * 0.7));
                g.LineTo(new Point(center.X + s, center.Y - s * 0.6));
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(Brushes.White, Stroke, lineCap: PenLineCap.Round,
                lineJoin: PenLineJoin.Round), check);
        }
    }

    private static void DrawArc(DrawingContext context, Pen pen, Point c, double r, double startDeg, double sweepDeg)
    {
        static Point At(Point c, double r, double deg)
        {
            var rad = deg * Math.PI / 180;
            return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
        }

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(c, r, startDeg), false);
            g.ArcTo(At(c, r, startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
    }
}
