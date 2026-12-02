using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering;

namespace LenoShot.VideoEditor;

/// <summary>
/// Mostra o quadro atual do vídeo e as anotações visíveis nesse instante. Com uma ferramenta
/// ativa, arrastar cria uma anotação; sem ferramenta (modo seleção), clicar seleciona e arrastar move.
/// As alças do elemento selecionado redimensionam em qualquer modo.
/// </summary>
public sealed class VideoSurface : Control
{
    private enum Edit { None, Move, Handle }

    private Bitmap? _frame;
    private VideoAnnotation? _creating;
    private Edit _edit;
    private int _handle;
    private Point _last;
    private Rect _dest;
    private double _scale = 1;
    private readonly Dictionary<VideoAnnotation, (Rect Bounds, VideoTool Tool, RenderTargetBitmap Bitmap)> _effects = [];

    public int VideoWidth { get; set; } = 1;
    public int VideoHeight { get; set; } = 1;
    public double Time { get; set; }

    /// <summary>Em reprodução o fade aparece; parado, os elementos são mostrados inteiros para poder editá-los.</summary>
    public bool Playing { get; set; }
    public IReadOnlyList<VideoAnnotation> Annotations { get; set; } = [];
    public VideoAnnotation? Selected { get; set; }

    /// <summary>Ferramenta ativa; null = modo seleção.</summary>
    public VideoTool? Tool { get; set; }
    public Avalonia.Media.Color Color { get; set; } = Avalonia.Media.Color.Parse("#FF453A");
    public double Thickness { get; set; } = 4;

    /// <summary>Intervalo (início, fim) de uma anotação nova.</summary>
    public Func<(double Start, double End)> NewRange { get; set; } = () => (0, 3);

    public event EventHandler<VideoAnnotation>? AnnotationCreated;
    public event EventHandler<VideoAnnotation?>? AnnotationSelected;
    /// <summary>Uma anotação existente está sendo movida ou redimensionada.</summary>
    public event EventHandler<VideoAnnotation>? AnnotationEdited;
    /// <summary>Terminou de mover ou redimensionar (soltou o botão).</summary>
    public event EventHandler? EditCompleted;

    public VideoSurface()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public Bitmap? Frame
    {
        get => _frame;
        set
        {
            var old = _frame;
            _frame = value;
            ClearEffects();
            InvalidateVisual();
            old?.Dispose();
        }
    }

    private void ClearEffects()
    {
        foreach (var e in _effects.Values)
            e.Bitmap.Dispose();
        _effects.Clear();
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(new SolidColorBrush(Avalonia.Media.Color.Parse("#141416")), null, new Rect(Bounds.Size));
        ComputeLayout();
        if (_dest.Width < 1)
            return;

        if (_frame is not null)
            context.DrawImage(_frame, new Rect(_frame.Size), _dest);
        else
            context.DrawRectangle(Brushes.Black, null, _dest);

        using (context.PushClip(_dest))
        using (context.PushTransform(Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_dest.X, _dest.Y)))
        {
            foreach (var a in Annotations)
            {
                if (!a.VisibleAt(Time) && a != _creating)
                    continue;
                // Fade-in/out nas pontas (o elemento em criação aparece inteiro)
                using (context.PushOpacity(a == _creating || !Playing ? 1 : a.FadeAt(Time)))
                {
                    if (a.IsEffect)
                        DrawEffect(context, a);
                    a.Draw(context, preview: true, selected: a == Selected);
                }
            }
        }

        // Alças do elemento selecionado (tamanho fixo na tela)
        if (Selected is { } sel && sel.VisibleAt(Time))
            foreach (var h in Handles(sel))
            {
                var c = new Point(_dest.X + h.X * _scale, _dest.Y + h.Y * _scale);
                context.DrawRectangle(Brushes.White, new Pen(Brushes.Black, 1), new Rect(c.X - 5, c.Y - 5, 10, 10), 2, 2);
            }
    }

    /// <summary>
    /// Pré-visualiza o desfoque/pixelização: reduz a região do quadro e a amplia de volta
    /// (suave = desfoque, em blocos = pixelado). O resultado fica em cache até o quadro mudar.
    /// </summary>
    private void DrawEffect(DrawingContext context, VideoAnnotation a)
    {
        if (_frame is null || a.Points.Count < 2)
            return;
        var b = a.Bounds.Intersect(new Rect(0, 0, VideoWidth, VideoHeight));
        if (b.Width < 2 || b.Height < 2)
            return;

        if (!_effects.TryGetValue(a, out var cached) || cached.Bounds != b || cached.Tool != a.Tool)
        {
            if (cached.Bitmap is not null)
                cached.Bitmap.Dispose();
            var block = a.Tool == VideoTool.Pixelate ? 12.0 : 16.0;
            var sw = Math.Max(2, (int)(b.Width / block));
            var sh = Math.Max(2, (int)(b.Height / block));
            var fx = _frame.PixelSize.Width / (double)VideoWidth;
            var fy = _frame.PixelSize.Height / (double)VideoHeight;
            var small = new RenderTargetBitmap(new PixelSize(sw, sh), new Vector(96, 96));
            using (var ctx = small.CreateDrawingContext())
                ctx.DrawImage(_frame, new Rect(b.X * fx, b.Y * fy, b.Width * fx, b.Height * fy), new Rect(0, 0, sw, sh));
            _effects[a] = cached = (b, a.Tool, small);
        }

        using (context.PushRenderOptions(new RenderOptions
        {
            BitmapInterpolationMode = a.Tool == VideoTool.Pixelate ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality,
        }))
            context.DrawImage(cached.Bitmap, new Rect(cached.Bitmap.Size), b);
    }

    private void ComputeLayout()
    {
        var bw = Bounds.Width;
        var bh = Bounds.Height;
        if (bw < 1 || bh < 1 || VideoWidth < 1 || VideoHeight < 1)
        {
            _dest = default;
            return;
        }
        _scale = Math.Min(bw / VideoWidth, bh / VideoHeight);
        var w = VideoWidth * _scale;
        var h = VideoHeight * _scale;
        _dest = new Rect((bw - w) / 2, (bh - h) / 2, w, h);
    }

    private Point ToVideo(Point p, bool clamp = true)
    {
        var x = (p.X - _dest.X) / _scale;
        var y = (p.Y - _dest.Y) / _scale;
        return clamp ? new Point(Math.Clamp(x, 0, VideoWidth), Math.Clamp(y, 0, VideoHeight)) : new Point(x, y);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        ComputeLayout();
        var p = ToVideo(e.GetPosition(this), clamp: false);

        // Alça do elemento selecionado: redimensiona, com qualquer ferramenta
        if (Selected is { } sel && sel.VisibleAt(Time) && HitHandle(sel, p) is >= 0 and var h)
        {
            _edit = Edit.Handle;
            _handle = h;
            e.Pointer.Capture(this);
            return;
        }

        if (Tool is not { } tool)
        {
            Selected = HitTest(p);
            AnnotationSelected?.Invoke(this, Selected);
            if (Selected is not null)
            {
                _edit = Edit.Move;
                _last = p;
                e.Pointer.Capture(this);
            }
            InvalidateVisual();
            return;
        }

        if (!new Rect(0, 0, VideoWidth, VideoHeight).Contains(p))
            return;

        var (start, end) = NewRange();
        var created = new VideoAnnotation { Tool = tool, Color = Color, Thickness = Thickness, Start = start, End = end };
        created.Points.Add(p);

        // Texto: um clique cria; o conteúdo é digitado no campo da janela
        if (tool == VideoTool.Text)
        {
            created.Text = "Texto";
            ((List<VideoAnnotation>)Annotations).Add(created);
            Selected = created;
            AnnotationCreated?.Invoke(this, created);
            InvalidateVisual();
            return;
        }

        _creating = created;
        if (tool != VideoTool.Pen)
            created.Points.Add(p);
        Selected = null;
        ((List<VideoAnnotation>)Annotations).Add(created);
        e.Pointer.Capture(this);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_edit != Edit.None && Selected is { } editing)
        {
            ComputeLayout();
            var q = ToVideo(e.GetPosition(this), clamp: false);
            if (_edit == Edit.Move)
            {
                var dx = q.X - _last.X;
                var dy = q.Y - _last.Y;
                for (var i = 0; i < editing.Points.Count; i++)
                    editing.Points[i] = new Point(editing.Points[i].X + dx, editing.Points[i].Y + dy);
                _last = q;
            }
            else
            {
                q = new Point(Math.Clamp(q.X, 0, VideoWidth), Math.Clamp(q.Y, 0, VideoHeight));
                if (editing.Tool == VideoTool.Arrow)
                {
                    editing.Points[_handle == 0 ? 0 : editing.Points.Count - 1] = q;
                }
                else
                {
                    var b = editing.Bounds;
                    Point[] corners = [b.TopLeft, b.TopRight, b.BottomRight, b.BottomLeft];
                    var opposite = corners[(_handle + 2) % 4];
                    editing.Points[0] = opposite;
                    editing.Points[^1] = q;
                    // A alça passa a ser a do canto onde o ponteiro está, mesmo que cruze o oposto
                    _handle = q.X >= opposite.X ? (q.Y >= opposite.Y ? 2 : 1) : (q.Y >= opposite.Y ? 3 : 0);
                }
            }
            InvalidateVisual();
            AnnotationEdited?.Invoke(this, editing);
            return;
        }

        if (_creating is null)
            return;
        var p = ToVideo(e.GetPosition(this));
        if (_creating.Tool == VideoTool.Pen)
            _creating.Points.Add(p);
        else
            _creating.Points[^1] = p;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_edit != Edit.None)
        {
            _edit = Edit.None;
            e.Pointer.Capture(null);
            EditCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (_creating is null)
            return;
        var done = _creating;
        _creating = null;
        e.Pointer.Capture(null);

        // Clique sem arrastar não cria nada (exceto um ponto de caneta)
        var tiny = done.Tool != VideoTool.Pen && done.Bounds is { Width: < 3, Height: < 3 } &&
                   (done.Tool != VideoTool.Arrow || Distance(done.Points[0], done.Points[^1]) < 3);
        if (tiny)
        {
            ((List<VideoAnnotation>)Annotations).Remove(done);
            InvalidateVisual();
            return;
        }

        Selected = done;
        AnnotationCreated?.Invoke(this, done);
        InvalidateVisual();
    }

    /// <summary>Pontos de controle: cantos (retângulo, efeitos) ou as duas pontas (seta). Caneta e texto só movem.</summary>
    private static List<Point> Handles(VideoAnnotation a)
    {
        if (a.Points.Count < 2)
            return [];
        return a.Tool switch
        {
            VideoTool.Rectangle or VideoTool.Blur or VideoTool.Pixelate =>
                [a.Bounds.TopLeft, a.Bounds.TopRight, a.Bounds.BottomRight, a.Bounds.BottomLeft],
            VideoTool.Arrow => [a.Points[0], a.Points[^1]],
            _ => [],
        };
    }

    private int HitHandle(VideoAnnotation a, Point p)
    {
        var handles = Handles(a);
        var radius = 9 / _scale;
        for (var i = 0; i < handles.Count; i++)
            if (Distance(handles[i], p) <= radius)
                return i;
        return -1;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private VideoAnnotation? HitTest(Point p)
    {
        var slop = Math.Max(6 / _scale, 4);
        for (var i = Annotations.Count - 1; i >= 0; i--)
        {
            var a = Annotations[i];
            if (!a.VisibleAt(Time) || a.Points.Count == 0)
                continue;
            var hit = a.Tool switch
            {
                VideoTool.Pen => a.Points.Any(q => Distance(q, p) <= slop + a.Thickness),
                VideoTool.Arrow => DistanceToSegment(p, a.Points[0], a.Points[^1]) <= slop + a.Thickness,
                VideoTool.Rectangle => a.Bounds.Inflate(slop + a.Thickness).Contains(p) &&
                                       !a.Bounds.Deflate(Math.Min(slop + a.Thickness, Math.Min(a.Bounds.Width, a.Bounds.Height) / 2)).Contains(p),
                _ => a.Bounds.Inflate(2).Contains(p),
            };
            if (hit)
                return a;
        }
        return null;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        var t = len2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        return Distance(p, new Point(a.X + t * dx, a.Y + t * dy));
    }
}
