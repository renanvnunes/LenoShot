using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using LenoShot.Capture;
using LenoShot.Scroll;
using LenoShot.Services;
using SkiaSharp;

namespace LenoShot.Controls;

/// <summary>
/// Menu circular de conversão, aberto onde está o mouse: a miniatura da imagem no centro e os
/// formatos em volta. Clicar num formato converte (como cópia ao lado do original), mostra um ✓
/// e fecha. Esc, clicar no centro ou fora fecha sem fazer nada. Teclas 1–8 escolhem o formato.
/// </summary>
public sealed class ConvertMenuWindow : FloatingWindow
{
    private const double Size = 300;
    private readonly RadialMenu _menu;
    private readonly IReadOnlyList<string> _paths;
    private readonly DateTime _openedAt = DateTime.UtcNow;
    private bool _busy;

    private ConvertMenuWindow(IReadOnlyList<string> paths) : base(asNotification: false)
    {
        _paths = paths;
        Title = "LenoShot — converter imagem";
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var current = paths.Select(ImageFormat.FromPath).Distinct().ToList();
        _menu = new RadialMenu
        {
            Caption = paths.Count == 1 ? Path.GetFileName(paths[0]) : $"{paths.Count} imagens",
            // Só desativa o formato atual quando todas as imagens já estão nele
            Current = current.Count == 1 ? current[0] : null,
        };
        _menu.Picked += async (_, format) => await ConvertAsync(format);
        _menu.Dismissed += (_, _) => Close();
        Content = _menu;

        Opened += (_, _) =>
        {
            Activate();
            FocusInput();
            _menu.Focus();
        };
        // Clicou fora (outra janela ganhou o foco): fecha. Ignora o início, quando o foco ainda
        // está chegando do gerenciador de arquivos.
        Deactivated += (_, _) =>
        {
            if (!_busy && DateTime.UtcNow - _openedAt > TimeSpan.FromMilliseconds(400))
                Close();
        };
    }

    /// <summary>Abre o menu para os arquivos, centralizado no mouse (sem sair do monitor).</summary>
    public static async Task ShowForAsync(IReadOnlyList<string> paths)
    {
        paths = paths.Where(File.Exists).ToList();
        if (paths.Count == 0)
        {
            SystemIntegration.Notify("Imagem não encontrada", "O arquivo não existe mais");
            return;
        }

        var (monitor, scaling) = ImageActions.ScreenAtPointer();
        var pointer = PointerInput.GetPointer();
        var side = (int)(Size * scaling);
        var x = Math.Clamp(pointer.X - side / 2, monitor.X, monitor.Right - side);
        var y = Math.Clamp(pointer.Y - side / 2, monitor.Y, monitor.Bottom - side);

        var window = new ConvertMenuWindow(paths);
        window.PlaceAt(new PixelRect(x, y, side, side), scaling);
        window.Show();

        // Disponibilidade dos formatos (ffmpeg/AV1) e miniatura chegam depois, sem atrasar a abertura
        var hasFfmpeg = Recording.ScreenRecorder.FindFfmpeg() is not null;
        foreach (var format in ImageFormat.All)
            if (!await ImageIO.CanWriteAsync(format))
                window._menu.Unavailable[format] = hasFfmpeg
                    ? "O ffmpeg deste computador não grava AVIF"
                    : "Precisa do ffmpeg instalado";
        window._menu.InvalidateVisual();
        window._menu.Thumbnail = await LoadThumbnailAsync(paths[0]);
        window._menu.InvalidateVisual();
    }

    private async Task ConvertAsync(ImageFormat format)
    {
        if (_busy)
            return;
        _busy = true;
        _menu.State = RadialMenu.Phase.Working;
        _menu.Chosen = format;

        var (created, failed) = await ImageActions.ConvertAsync(_paths, format);

        if (created.Count > 0)
        {
            _menu.State = RadialMenu.Phase.Done;
            await Task.Delay(550);
        }
        Close();
        ImageActions.NotifyConverted(format, created, failed);
    }

    private static async Task<Bitmap?> LoadThumbnailAsync(string path)
    {
        try
        {
            using var full = await ImageIO.LoadAsync(path);
            if (full is null)
                return null;
            return await Task.Run(() =>
            {
                const int max = 200;
                var scale = Math.Min(1.0, (double)max / Math.Max(full.Width, full.Height));
                var info = new SKImageInfo(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)),
                    SKColorType.Bgra8888, SKAlphaType.Premul);
                using var small = full.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                using var data = small.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = new MemoryStream(data.ToArray());
                return new Bitmap(stream);
            });
        }
        catch
        {
            return null;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _menu.Thumbnail?.Dispose();
    }

    /// <summary>O desenho e a interação do menu circular.</summary>
    private sealed class RadialMenu : Control
    {
        public enum Phase { Choosing, Working, Done }

        private const double Outer = Size / 2 - 6;
        private const double Inner = 62;
        private const double Gap = 2.5; // graus entre as fatias

        private static readonly IBrush Panel = new SolidColorBrush(Color.Parse("#F01B1B1E"));
        private static readonly IBrush Slice = new SolidColorBrush(Color.Parse("#26262A"));
        private static readonly IBrush SliceDisabled = new SolidColorBrush(Color.Parse("#1F1F22"));
        private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#5A5A60"));
        private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#E3E3E8"));
        private static readonly IBrush SubText = new SolidColorBrush(Color.Parse("#A1A1A6"));

        private int _hover = -1;
        private bool _hoverCenter;
        private double _appear;   // 0 → 1 ao abrir
        private double _spin;
        private TimeSpan? _last;

        public string Caption { get; init; } = "";
        public ImageFormat? Current { get; init; }
        public Bitmap? Thumbnail { get; set; }
        public Dictionary<ImageFormat, string> Unavailable { get; } = [];
        public ImageFormat? Chosen { get; set; }

        private Phase _state;
        public Phase State
        {
            get => _state;
            set { _state = value; StartAnimation(); }
        }

        public event EventHandler<ImageFormat>? Picked;
        public event EventHandler? Dismissed;

        public RadialMenu()
        {
            Focusable = true;
            Cursor = new Cursor(StandardCursorType.Hand);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            StartAnimation();
        }

        private bool _animating;

        private void StartAnimation()
        {
            if (_animating || TopLevel.GetTopLevel(this) is not { } top)
                return;
            _animating = true;
            _last = null;
            top.RequestAnimationFrame(Tick);
        }

        private void Tick(TimeSpan now)
        {
            var dt = _last is { } last ? Math.Clamp((now - last).TotalSeconds, 0, 0.1) : 0;
            _last = now;
            _appear = Math.Min(1, _appear + dt / 0.14);
            if (State == Phase.Working)
                _spin = (_spin + dt * 320) % 360;
            InvalidateVisual();

            if ((_appear >= 1 && State != Phase.Working) || TopLevel.GetTopLevel(this) is not { } top)
            {
                _animating = false;
                return;
            }
            top.RequestAnimationFrame(Tick);
        }

        private bool IsEnabledAt(int index) =>
            ImageFormat.All[index] != Current && !Unavailable.ContainsKey(ImageFormat.All[index]);

        private Point Center => new(Bounds.Width / 2, Bounds.Height / 2);

        /// <summary>Fatia sob o ponto (-1 = nenhuma), começando no topo, sentido horário.</summary>
        private int SliceAt(Point p)
        {
            var v = p - Center;
            var dist = Math.Sqrt(v.X * v.X + v.Y * v.Y);
            if (dist < Inner || dist > Outer)
                return -1;
            var angle = (Math.Atan2(v.Y, v.X) * 180 / Math.PI + 90 + 360 + 180.0 / ImageFormat.All.Length) % 360;
            return (int)(angle / (360.0 / ImageFormat.All.Length));
        }

        private bool InCenter(Point p)
        {
            var v = p - Center;
            return v.X * v.X + v.Y * v.Y < Inner * Inner;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (State != Phase.Choosing)
                return;
            var p = e.GetPosition(this);
            var hover = SliceAt(p);
            var center = InCenter(p);
            if (hover != _hover || center != _hoverCenter)
            {
                _hover = hover;
                _hoverCenter = center;
                ToolTip.SetTip(this, hover >= 0 && Unavailable.TryGetValue(ImageFormat.All[hover], out var why) ? why : null);
                InvalidateVisual();
            }
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            _hover = -1;
            _hoverCenter = false;
            InvalidateVisual();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (State != Phase.Choosing)
                return;
            var p = e.GetPosition(this);
            var index = SliceAt(p);
            if (index >= 0)
            {
                if (IsEnabledAt(index))
                    Picked?.Invoke(this, ImageFormat.All[index]);
            }
            else
                Dismissed?.Invoke(this, EventArgs.Empty); // centro ou cantos transparentes
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (State != Phase.Choosing)
                return;
            if (e.Key == Key.Escape)
                Dismissed?.Invoke(this, EventArgs.Empty);
            else if (e.Key is >= Key.D1 and <= Key.D8 or >= Key.NumPad1 and <= Key.NumPad8)
            {
                var index = e.Key >= Key.NumPad1 ? e.Key - Key.NumPad1 : e.Key - Key.D1;
                if (index < ImageFormat.All.Length && IsEnabledAt(index))
                    Picked?.Invoke(this, ImageFormat.All[index]);
            }
        }

        public override void Render(DrawingContext context)
        {
            var c = Center;
            var eased = 1 - Math.Pow(1 - _appear, 3);
            using var _ = context.PushTransform(
                Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateScale(0.86 + 0.14 * eased, 0.86 + 0.14 * eased) *
                Matrix.CreateTranslation(c.X, c.Y));
            using var __ = context.PushOpacity(eased);

            var accent = new SolidColorBrush(AccentTheme.Color);

            // Fundo: disco escuro com borda sutil
            context.DrawEllipse(Panel, new Pen(new SolidColorBrush(Color.Parse("#22FFFFFF")), 1), c, Outer + 4, Outer + 4);

            // Fatias
            var count = ImageFormat.All.Length;
            var step = 360.0 / count;
            for (var i = 0; i < count; i++)
            {
                var format = ImageFormat.All[i];
                var enabled = IsEnabledAt(i);
                var start = -90 - step / 2 + i * step + Gap / 2;
                var sweep = step - Gap;
                var highlighted = (State == Phase.Choosing && i == _hover && enabled) || (State != Phase.Choosing && format == Chosen);
                var fill = highlighted ? accent : enabled ? Slice : SliceDisabled;
                context.DrawGeometry(fill, null, Wedge(c, Inner + 4, Outer - 2, start, sweep));

                var mid = (start + sweep / 2) * Math.PI / 180;
                var r = (Inner + Outer) / 2 + 1;
                var label = new FormattedText(format.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Inter", FontStyle.Normal, highlighted ? FontWeight.SemiBold : FontWeight.Medium), 13,
                    highlighted ? Brushes.White : enabled ? Text : Muted);
                context.DrawText(label, new Point(c.X + r * Math.Cos(mid) - label.Width / 2, c.Y + r * Math.Sin(mid) - label.Height / 2));
            }

            // Centro: miniatura em círculo, com o nome por baixo
            var thumbRadius = Inner - 6;
            var circle = new EllipseGeometry(new Rect(c.X - thumbRadius, c.Y - thumbRadius, thumbRadius * 2, thumbRadius * 2));
            context.DrawGeometry(new SolidColorBrush(Color.Parse("#141416")), null, circle);
            if (Thumbnail is { } thumb)
            {
                var s = thumbRadius * 2 / Math.Min(thumb.Size.Width, thumb.Size.Height); // cobre o círculo
                var w = thumb.Size.Width * s;
                var h = thumb.Size.Height * s;
                using (context.PushGeometryClip(circle))
                {
                    context.DrawImage(thumb, new Rect(c.X - w / 2, c.Y - h / 2, w, h));
                    // Véu escuro: deixa o texto do centro legível
                    context.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(State == Phase.Choosing && !_hoverCenter ? 70 : 170), 0, 0, 0)),
                        null, c, thumbRadius, thumbRadius);
                }
            }

            if (State == Phase.Working)
                DrawSpinner(context, c, accent);
            else if (State == Phase.Done)
                DrawCheck(context, c, accent);
            else if (_hoverCenter)
                DrawCentered(context, c, "Fechar", 12, Text);
            else if (_hover >= 0 && IsEnabledAt(_hover))
                DrawCentered(context, c, $"→ {ImageFormat.All[_hover].Label}", 15, Text, FontWeight.SemiBold);
            else if (Thumbnail is null)
                DrawCentered(context, c, Caption, 11, SubText);

            // Nome do arquivo numa pílula embaixo do centro
            if (State == Phase.Choosing && !_hoverCenter && _hover < 0 && Thumbnail is not null)
            {
                var name = Caption.Length > 22 ? Caption[..20] + "…" : Caption;
                var t = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 10.5, Text);
                var pill = new Rect(c.X - t.Width / 2 - 7, c.Y + thumbRadius - t.Height - 10, t.Width + 14, t.Height + 4);
                context.DrawRectangle(new SolidColorBrush(Color.Parse("#B0000000")), null, pill, pill.Height / 2, pill.Height / 2);
                context.DrawText(t, new Point(pill.X + 7, pill.Y + 2));
            }
        }

        private static void DrawCentered(DrawingContext context, Point c, string text, double size, IBrush brush,
            FontWeight weight = FontWeight.Medium)
        {
            var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Inter", FontStyle.Normal, weight), size, brush) { MaxTextWidth = Inner * 1.6, TextAlignment = TextAlignment.Center };
            context.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
        }

        private void DrawSpinner(DrawingContext context, Point c, IBrush accent)
        {
            const double r = 18;
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#40FFFFFF")), 3), c, r, r);
            var a0 = (_spin - 90) * Math.PI / 180;
            var a1 = (_spin) * Math.PI / 180;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false);
                ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Avalonia.Size(r, r), 0, false, SweepDirection.Clockwise);
                ctx.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(accent, 3, lineCap: PenLineCap.Round), g);
        }

        private static void DrawCheck(DrawingContext context, Point c, IBrush accent)
        {
            context.DrawEllipse(accent, null, c, 22, 22);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(c.X - 9, c.Y + 1), false);
                ctx.LineTo(new Point(c.X - 3, c.Y + 7));
                ctx.LineTo(new Point(c.X + 10, c.Y - 7));
                ctx.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(Brushes.White, 3, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), g);
        }

        /// <summary>Fatia de anel entre os raios, de <paramref name="startDeg"/> por <paramref name="sweepDeg"/> graus.</summary>
        private static Geometry Wedge(Point c, double r0, double r1, double startDeg, double sweepDeg)
        {
            Point At(double r, double deg)
            {
                var rad = deg * Math.PI / 180;
                return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
            }

            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(At(r0, startDeg), true);
                ctx.LineTo(At(r1, startDeg));
                ctx.ArcTo(At(r1, startDeg + sweepDeg), new Avalonia.Size(r1, r1), 0, false, SweepDirection.Clockwise);
                ctx.LineTo(At(r0, startDeg + sweepDeg));
                ctx.ArcTo(At(r0, startDeg), new Avalonia.Size(r0, r0), 0, false, SweepDirection.CounterClockwise);
                ctx.EndFigure(true);
            }
            return g;
        }
    }
}
