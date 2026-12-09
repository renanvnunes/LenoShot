using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace LenoShot.VideoEditor;

/// <summary>
/// Linha do tempo com miniaturas: o trecho entre as alças é o que será exportado, a linha branca é a
/// posição atual, trechos removidos aparecem escurecidos e cada anotação tem uma barra embaixo
/// (arraste para mover no tempo; as pontas ajustam quando aparece e some).
/// </summary>
public sealed class TrimBar : Control
{
    private const double Pad = 12;
    private const double HandleWidth = 10;
    private const double TrackY = 8;
    private const double TrackH = 26;
    private const double RowHeight = 11;
    private const int MaxRows = 6;

    private enum Drag { None, Start, End, Seek, AnnStart, AnnEnd, AnnMove, Range, RangeStart, RangeEnd, SpeedMove, SpeedStart, SpeedEnd }
    private Drag _drag;
    private VideoAnnotation? _dragAnn;
    private double _dragGrab;
    private double _dragLength;
    private Bitmap? _thumbs;
    private double _rangeAnchor;
    private double _pressX;
    private bool _rangeMoved;
    private SpeedRun _speedRun;
    private double _speedGrab;
    private bool _speedMoved;
    private readonly Cursor _hand = new(StandardCursorType.Hand);
    private readonly Cursor _cross = new(StandardCursorType.Cross);
    private readonly Cursor _move = new(StandardCursorType.SizeAll);
    private readonly Cursor _resize = new(StandardCursorType.SizeWestEast);

    /// <summary>Trecho contínuo com a mesma velocidade (pode juntar várias divisões).</summary>
    public readonly record struct SpeedRun(double Start, double End, double Speed);

    /// <summary>Trecho de velocidade sendo movido/redimensionado: de onde veio e para onde vai.</summary>
    public sealed record SpeedEdit(SpeedRun From, double Start, double End);

    public double Duration { get; set; } = 1;
    public double Start { get; private set; }
    public double End { get; private set; } = 1;
    public double Position { get; private set; }
    public IReadOnlyList<VideoAnnotation> Annotations { get; set; } = [];
    public IReadOnlyList<Segment> Segments { get; set; } = [];
    public VideoAnnotation? Selected { get; set; }

    /// <summary>Faixa de miniaturas (quadros lado a lado) e quantos quadros ela tem.</summary>
    public int ThumbCount { get; set; } = 30;

    public Bitmap? Thumbs
    {
        get => _thumbs;
        set
        {
            var old = _thumbs;
            _thumbs = value;
            InvalidateVisual();
            old?.Dispose();
        }
    }

    /// <summary>Modo "selecionar trecho": arrastar na faixa marca um trecho em vez de só mover a posição.</summary>
    public bool RangeMode
    {
        get => _rangeMode;
        set
        {
            _rangeMode = value;
            Cursor = value ? _cross : _hand;
        }
    }
    private bool _rangeMode;
    public double? RangeStart { get; private set; }
    public double? RangeEnd { get; private set; }
    public bool HasRange => RangeStart is not null && RangeEnd is not null;

    /// <summary>Seleciona um trecho por código (ex.: ao clicar num trecho de velocidade).</summary>
    public void SelectRange(double start, double end)
    {
        RangeStart = start;
        RangeEnd = end;
        InvalidateVisual();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearRange()
    {
        RangeStart = RangeEnd = null;
        InvalidateVisual();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>O trecho selecionado mudou (criado, ajustado ou limpo).</summary>
    public event EventHandler? RangeChanged;

    /// <summary>O usuário moveu uma alça de corte.</summary>
    public event EventHandler? TrimChanged;
    /// <summary>O usuário clicou numa barra de anotação (selecionou).</summary>
    public event EventHandler<VideoAnnotation>? AnnotationClicked;
    /// <summary>O usuário está mudando início/fim de uma anotação arrastando a barra.</summary>
    public event EventHandler<VideoAnnotation>? AnnotationEdited;
    /// <summary>Terminou de arrastar uma barra de anotação.</summary>
    public event EventHandler? EditCompleted;
    /// <summary>O usuário escolheu um instante arrastando ou clicando na faixa.</summary>
    public event EventHandler? Seeked;

    /// <summary>Começou a arrastar um trecho de velocidade (rótulo/faixa move, bordas mudam a duração).</summary>
    public event EventHandler<SpeedRun>? SpeedEditStarted;
    /// <summary>O trecho de velocidade foi para uma nova posição/duração (durante o arraste).</summary>
    public event EventHandler<SpeedEdit>? SpeedEdited;
    /// <summary>Soltou o trecho de velocidade; true se mudou algo (false = só clicou).</summary>
    public event EventHandler<bool>? SpeedEditCompleted;

    public TrimBar()
    {
        Height = 50;
        Cursor = _hand;
    }

    /// <summary>Trechos contínuos com velocidade diferente de 1× (removidos ficam de fora).</summary>
    public List<SpeedRun> SpeedRuns()
    {
        var runs = new List<SpeedRun>();
        SpeedRun? open = null;
        foreach (var sg in Segments)
        {
            if (sg.Removed || Math.Abs(sg.Speed - 1) < 0.001)
            {
                if (open is { } o) runs.Add(o);
                open = null;
                continue;
            }
            if (open is { } cur && Math.Abs(cur.Speed - sg.Speed) < 0.001 && Math.Abs(cur.End - sg.Start) < 0.001)
                open = cur with { End = sg.End };
            else
            {
                if (open is { } o) runs.Add(o);
                open = new SpeedRun(sg.Start, sg.End, sg.Speed);
            }
        }
        if (open is { } last) runs.Add(last);
        return runs;
    }

    private static Color SpeedTone(double speed) => speed > 1 ? Color.Parse("#FF9F0A") : Color.Parse("#0A84FF");

    private static FormattedText SpeedLabel(double speed) =>
        new($"{speed.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)}×",
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.Black);

    /// <summary>Rótulo "2×" do trecho (null quando o trecho é estreito demais para ele).</summary>
    private Rect? SpeedPill(SpeedRun run, FormattedText label)
    {
        var sx = X(run.Start);
        var sw = Math.Max(2, X(run.End) - sx);
        return sw > 26 ? new Rect(sx + 3, TrackY + 3, label.Width + 10, label.Height + 2) : null;
    }

    /// <summary>O que há sob o ponteiro num trecho de velocidade: rótulo/faixa (mover) ou bordas (duração).</summary>
    private (Drag Kind, SpeedRun Run)? HitSpeed(Point pos)
    {
        if (pos.Y < TrackY - 3 || pos.Y > TrackY + TrackH + 3)
            return null;
        var x = pos.X;
        var runs = SpeedRuns();

        // Bordas: a mais próxima ganha; na divisa entre dois trechos, vale o lado do ponteiro.
        // As alças de corte (início/fim da exportação) têm prioridade.
        var nearTrim = Math.Min(Math.Abs(x - X(Start)), Math.Abs(x - X(End))) <= HandleWidth / 2 + 1;
        (Drag Kind, SpeedRun Run)? edge = null;
        var best = 6.0;
        foreach (var run in runs)
        {
            var ds = Math.Abs(x - X(run.Start));
            var de = Math.Abs(x - X(run.End));
            if (ds < best || (ds == best && x >= X(run.Start))) { best = ds; edge = (Drag.SpeedStart, run); }
            if (de < best || (de == best && x <= X(run.End))) { best = de; edge = (Drag.SpeedEnd, run); }
        }
        if (edge is not null && !nearTrim)
            return edge;

        foreach (var run in runs)
        {
            var sx = X(run.Start);
            var ex = X(run.End);
            if (x < sx || x > ex)
                continue;
            var onStrip = pos.Y >= TrackY + TrackH - 9;
            var onPill = SpeedPill(run, SpeedLabel(run.Speed)) is { } pill && pill.Inflate(2).Contains(pos);
            if (onStrip || onPill)
                return (Drag.SpeedMove, run);
        }
        return null;
    }

    /// <summary>Ajusta a altura ao número de anotações (uma linha para cada, até o limite).</summary>
    public void RefreshLayout()
    {
        var h = TrackY + TrackH + 8 + Math.Min(Annotations.Count, MaxRows) * RowHeight + 4;
        if (Math.Abs(Height - h) > 0.5)
            Height = h;
        InvalidateVisual();
    }

    private static double RowY(int index) => TrackY + TrackH + 6 + (index % MaxRows) * RowHeight;

    private Rect AnnRect(int index)
    {
        var a = Annotations[index];
        return new Rect(X(a.Start), RowY(index), Math.Max(6, X(a.End) - X(a.Start)), RowHeight - 3);
    }

    public void SetRange(double duration, double start, double end)
    {
        Duration = Math.Max(0.1, duration);
        Start = Math.Clamp(start, 0, Duration);
        End = Math.Clamp(end, Start, Duration);
        InvalidateVisual();
    }

    public void SetPosition(double t)
    {
        Position = Math.Clamp(t, 0, Duration);
        InvalidateVisual();
    }

    private double TrackWidth => Math.Max(1, Bounds.Width - 2 * Pad);
    private double X(double t) => Pad + t / Duration * TrackWidth;
    private double T(double x) => Math.Clamp((x - Pad) / TrackWidth * Duration, 0, Duration);

    private static readonly IBrush TrackBrush = new SolidColorBrush(Color.Parse("#1D1D20"));

    public override void Render(DrawingContext context)
    {
        var accent = (Application.Current?.TryFindResource("Accent", out var r) == true && r is IBrush b) ? b : Brushes.CornflowerBlue;
        var track = new Rect(Pad, TrackY, TrackWidth, TrackH);
        context.DrawRectangle(TrackBrush, null, track, 6, 6);

        // Miniaturas: repete quadros ao longo da faixa, cada um no instante que representa
        if (_thumbs is { } thumbs && ThumbCount > 0)
        {
            var tileW = thumbs.PixelSize.Width / (double)ThumbCount;
            var tileH = (double)thumbs.PixelSize.Height;
            var dw = TrackH * tileW / tileH;
            using (context.PushClip(track))
                for (var x = 0.0; x < track.Width; x += dw)
                {
                    var t = (x + dw / 2) / track.Width * Duration;
                    var idx = Math.Clamp((int)(t / Duration * ThumbCount), 0, ThumbCount - 1);
                    context.DrawImage(thumbs, new Rect(idx * tileW, 0, tileW, tileH), new Rect(track.X + x, track.Y, dw, TrackH));
                }
        }

        // Fora do corte e trechos removidos: escurecidos
        var dim = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0));
        context.DrawRectangle(dim, null, new Rect(track.X, track.Y, Math.Max(0, X(Start) - track.X), TrackH));
        context.DrawRectangle(dim, null, new Rect(X(End), track.Y, Math.Max(0, track.Right - X(End)), TrackH));
        var removed = new SolidColorBrush(Color.FromArgb(245, 214, 40, 52));
        foreach (var s in Segments)
        {
            if (s.Removed)
            {
                var rx = X(s.Start);
                var rw = Math.Max(1, X(s.End) - rx);
                context.DrawRectangle(removed, null, new Rect(rx, track.Y, rw, TrackH));
                if (rw > 70)
                {
                    var label = new FormattedText("removido", System.Globalization.CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.White);
                    context.DrawText(label, new Point(rx + (rw - label.Width) / 2, track.Y + (TrackH - label.Height) / 2));
                }
            }
        }
        // Trechos com velocidade própria: faixa colorida forte (laranja = mais rápido, azul = mais lento).
        // O rótulo e a faixa de baixo arrastam o trecho; as bordas mudam a duração.
        foreach (var run in SpeedRuns())
        {
            var sx = X(run.Start);
            var sw = Math.Max(2, X(run.End) - sx);
            var tone = SpeedTone(run.Speed);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(120, tone.R, tone.G, tone.B)), null, new Rect(sx, track.Y, sw, TrackH));
            context.DrawRectangle(new SolidColorBrush(tone), null, new Rect(sx, track.Bottom - 5, sw, 5));
            // Bordas: alças finas para indicar que dá para puxar
            foreach (var hx in new[] { sx, sx + sw - 2 })
                context.DrawRectangle(new SolidColorBrush(tone), null, new Rect(hx, track.Y, 2, TrackH));
            var label = SpeedLabel(run.Speed);
            if (SpeedPill(run, label) is { } pill)
            {
                context.DrawRectangle(new SolidColorBrush(tone), null, pill, 4, 4);
                context.DrawText(label, new Point(pill.X + 5, pill.Y + 1));
            }
        }

        // Divisões entre trechos
        foreach (var s in Segments)
            if (s.Start > 0.001)
                context.DrawLine(new Pen(Brushes.White, 1), new Point(X(s.Start), track.Y), new Point(X(s.Start), track.Bottom));

        // Trecho selecionado para editar (velocidade / remover)
        if (RangeStart is { } rs && RangeEnd is { } re)
        {
            var box = new Rect(X(rs), track.Y - 2, Math.Max(2, X(re) - X(rs)), TrackH + 4);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(80, 255, 214, 10)), new Pen(new SolidColorBrush(Color.Parse("#FFD60A")), 2), box, 3, 3);
            foreach (var hx in new[] { box.X - 3, box.Right - 3 })
                context.DrawRectangle(new SolidColorBrush(Color.Parse("#FFD60A")), null, new Rect(hx, box.Y - 2, 6, box.Height + 4), 2);
        }

        // Trecho exportado
        var sel = new Rect(X(Start), track.Y, Math.Max(2, X(End) - X(Start)), track.Height);
        context.DrawRectangle(null, new Pen(accent, 2), sel, 4, 4);
        foreach (var x in new[] { X(Start) - HandleWidth / 2, X(End) - HandleWidth / 2 })
            context.DrawRectangle(accent, null, new Rect(x, track.Y - 3, HandleWidth, track.Height + 6), 3, 3);

        // Anotações: uma linha para cada
        for (var i = 0; i < Annotations.Count; i++)
        {
            var a = Annotations[i];
            var color = a.IsEffect ? Color.Parse("#9A9AA2") : a.Color;
            var rect = AnnRect(i);
            context.DrawRectangle(new SolidColorBrush(color), a == Selected ? new Pen(Brushes.White, 1.5) : null, rect, 3, 3);
            if (a == Selected)
                foreach (var hx in new[] { rect.X, rect.Right - 3 })
                    context.DrawRectangle(Brushes.White, null, new Rect(hx, rect.Y + 1, 3, rect.Height - 2), 1);
        }

        // Posição atual
        var px = X(Position);
        context.DrawLine(new Pen(Brushes.White, 2), new Point(px, 2), new Point(px, track.Bottom + 4));
        context.DrawEllipse(Brushes.White, null, new Point(px, 3), 4, 4);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var pos = e.GetPosition(this);
        var x = pos.X;

        // Barras das anotações têm prioridade na área abaixo da faixa
        for (var i = Annotations.Count - 1; i >= 0; i--)
        {
            var rect = AnnRect(i);
            if (pos.Y < rect.Y - 1 || pos.Y > rect.Bottom + 1 || x < rect.X - 4 || x > rect.Right + 4)
                continue;
            var a = Annotations[i];
            _dragAnn = a;
            _dragLength = a.End - a.Start;
            _dragGrab = T(x) - a.Start;
            _drag = Math.Abs(x - rect.X) <= 6 ? Drag.AnnStart : Math.Abs(x - rect.Right) <= 6 ? Drag.AnnEnd : Drag.AnnMove;
            e.Pointer.Capture(this);
            AnnotationClicked?.Invoke(this, a);
            return;
        }

        // Trechos de velocidade: rótulo/faixa movem, bordas mudam a duração
        if (HitSpeed(pos) is { } hit)
        {
            _drag = hit.Kind;
            _speedRun = hit.Run;
            _speedGrab = T(x) - hit.Run.Start;
            _speedMoved = false;
            _pressX = x;
            e.Pointer.Capture(this);
            SpeedEditStarted?.Invoke(this, hit.Run);
            SelectRange(hit.Run.Start, hit.Run.End);
            return;
        }

        if (RangeMode)
        {
            // Alças do trecho já marcado: ajustam; no resto da faixa, arrastar marca um trecho novo
            if (RangeStart is { } a0 && RangeEnd is { } b0 && Math.Min(Math.Abs(x - X(a0)), Math.Abs(x - X(b0))) <= 8)
                _drag = Math.Abs(x - X(a0)) <= Math.Abs(x - X(b0)) ? Drag.RangeStart : Drag.RangeEnd;
            else
            {
                _drag = Drag.Range;
                _rangeAnchor = T(x);
                _pressX = x;
                _rangeMoved = false;
            }
            e.Pointer.Capture(this);
            return;
        }

        var nearStart = Math.Abs(x - X(Start));
        var nearEnd = Math.Abs(x - X(End));
        if (Math.Min(nearStart, nearEnd) <= HandleWidth)
            _drag = nearStart <= nearEnd ? Drag.Start : Drag.End;
        else
            _drag = Drag.Seek;
        e.Pointer.Capture(this);
        Apply(x);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag != Drag.None)
        {
            Apply(e.GetPosition(this).X);
            return;
        }

        // Cursor conforme o que está sob o ponteiro
        var hit = HitSpeed(e.GetPosition(this));
        var cursor = hit?.Kind switch
        {
            Drag.SpeedMove => _move,
            Drag.SpeedStart or Drag.SpeedEnd => _resize,
            _ => RangeMode ? _cross : _hand,
        };
        if (!ReferenceEquals(Cursor, cursor))
            Cursor = cursor;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var wasAnnotation = _drag is Drag.AnnStart or Drag.AnnEnd or Drag.AnnMove;
        var wasSpeed = _drag is Drag.SpeedMove or Drag.SpeedStart or Drag.SpeedEnd;
        if (_drag == Drag.Range && !_rangeMoved)
        {
            // Clique sem arrastar: só vai até o ponto
            Position = _rangeAnchor;
            InvalidateVisual();
            Seeked?.Invoke(this, EventArgs.Empty);
        }
        _drag = Drag.None;
        _dragAnn = null;
        e.Pointer.Capture(null);
        if (wasAnnotation)
            EditCompleted?.Invoke(this, EventArgs.Empty);
        if (wasSpeed)
            SpeedEditCompleted?.Invoke(this, _speedMoved);
    }

    private void Apply(double x)
    {
        var t = T(x);
        switch (_drag)
        {
            case Drag.AnnStart when _dragAnn is { } a:
                a.Start = Math.Min(t, a.End - 0.1);
                InvalidateVisual();
                AnnotationEdited?.Invoke(this, a);
                break;
            case Drag.AnnEnd when _dragAnn is { } a:
                a.End = Math.Max(t, a.Start + 0.1);
                InvalidateVisual();
                AnnotationEdited?.Invoke(this, a);
                break;
            case Drag.AnnMove when _dragAnn is { } a:
                a.Start = Math.Clamp(t - _dragGrab, 0, Math.Max(0, Duration - _dragLength));
                a.End = a.Start + _dragLength;
                InvalidateVisual();
                AnnotationEdited?.Invoke(this, a);
                break;
            case Drag.Start:
                Start = Math.Max(0, Math.Min(t, End - 0.1));
                Position = Start;
                InvalidateVisual();
                TrimChanged?.Invoke(this, EventArgs.Empty);
                Seeked?.Invoke(this, EventArgs.Empty);
                break;
            case Drag.End:
                End = Math.Min(Duration, Math.Max(t, Start + 0.1));
                Position = End;
                InvalidateVisual();
                TrimChanged?.Invoke(this, EventArgs.Empty);
                Seeked?.Invoke(this, EventArgs.Empty);
                break;
            case Drag.Range:
                if (!_rangeMoved && Math.Abs(x - _pressX) < 5)
                    break;
                _rangeMoved = true;
                RangeStart = Math.Min(_rangeAnchor, t);
                RangeEnd = Math.Max(_rangeAnchor, t);
                InvalidateVisual();
                RangeChanged?.Invoke(this, EventArgs.Empty);
                break;
            case Drag.RangeStart when RangeEnd is { } end:
                RangeStart = Math.Min(t, end - 0.1);
                InvalidateVisual();
                RangeChanged?.Invoke(this, EventArgs.Empty);
                break;
            case Drag.RangeEnd when RangeStart is { } begin:
                RangeEnd = Math.Max(t, begin + 0.1);
                InvalidateVisual();
                RangeChanged?.Invoke(this, EventArgs.Empty);
                break;
            case Drag.SpeedMove or Drag.SpeedStart or Drag.SpeedEnd:
            {
                if (!_speedMoved && Math.Abs(x - _pressX) < 3)
                    break;
                _speedMoved = true;
                var run = _speedRun;
                double ns, ne;
                if (_drag == Drag.SpeedMove)
                {
                    var length = run.End - run.Start;
                    ns = Math.Clamp(t - _speedGrab, 0, Math.Max(0, Duration - length));
                    ne = ns + length;
                }
                else if (_drag == Drag.SpeedStart)
                {
                    ns = Math.Clamp(t, 0, run.End - 0.1);
                    ne = run.End;
                }
                else
                {
                    ns = run.Start;
                    ne = Math.Clamp(t, run.Start + 0.1, Duration);
                }
                SpeedEdited?.Invoke(this, new SpeedEdit(run, ns, ne));
                SelectRange(ns, ne);
                break;
            }
            case Drag.Seek:
                Position = t;
                InvalidateVisual();
                Seeked?.Invoke(this, EventArgs.Empty);
                break;
        }
    }
}
