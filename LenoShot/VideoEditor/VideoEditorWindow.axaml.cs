using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LenoShot.Controls;
using LenoShot.Overlay;
using LenoShot.Recording;
using LenoShot.Services;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;

namespace LenoShot.VideoEditor;

/// <summary>
/// Editor de vídeo depois da gravação: pré-visualização (ffmpeg), corte, divisão e remoção de trechos,
/// anotações (caneta, retângulo, seta, texto), desfoque e pixelização que aparecem só durante um
/// intervalo, e exportação para MP4, WebM ou GIF com tamanho, qualidade e velocidade à escolha.
/// </summary>
public partial class VideoEditorWindow : ChromeWindow
{
    private static readonly Color[] Palette =
    [
        Color.Parse("#FF453A"), Color.Parse("#FFD60A"), Color.Parse("#32D74B"),
        Color.Parse("#0A84FF"), Color.Parse("#FFFFFF"), Color.Parse("#000000"),
    ];

    private static readonly double[] Speeds = [0.5, 0.75, 1, 1.5, 2, 4];
    private static readonly int[] Heights = [0, 1080, 720, 480];

    private sealed record Snapshot(List<VideoAnnotation> Annotations, List<Segment> Segments, int Selected);

    private readonly string _path;
    private readonly VideoInfo _info;
    private readonly double _factor; // vídeos grandes: traços e texto proporcionalmente maiores
    private readonly List<VideoAnnotation> _annotations = [];
    private readonly List<Segment> _segments = [];
    private List<Segment>? _speedBase; // estado antes de arrastar um trecho de velocidade
    private readonly List<(VideoTool? Tool, Button Button)> _toolButtons = [];
    private readonly List<Snapshot> _history = [];
    private int _historyIndex = -1;
    private VideoAnnotation? _clipboard;

    private bool _syncing;
    private double _position;
    private double _trimStart;
    private double _trimEnd;
    private VideoTool? _tool = VideoTool.Rectangle;
    private Color _color = Palette[0];

    // Quadro parado: um pedido por vez ao ffmpeg; o último pedido vence
    private bool _fetching;
    private double _wantedTime = -1;

    private CancellationTokenSource? _play;
    private CancellationTokenSource? _export;
    private readonly DispatcherTimer _discardTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _discardArmed;

    public VideoEditorWindow() : this("", new VideoInfo(10, 640, 360, 30, false)) { }

    public VideoEditorWindow(string path, VideoInfo info, bool fromRecording = false)
    {
        InitializeComponent();
        Icon = AppIcon.Create();
        _path = path;
        _info = info;
        _trimEnd = info.Duration;
        _factor = Math.Max(1, info.Height / 720.0);
        _segments.Add(new Segment(0, info.Duration));

        InfoText.Text = $"{Path.GetFileName(path)}  ·  {info.Width} × {info.Height}  ·  {Format(info.Duration)}";

        Surface.VideoWidth = info.Width;
        Surface.VideoHeight = info.Height;
        Surface.Annotations = _annotations;
        Surface.Thickness = ThicknessSlider.Value * _factor;
        Surface.Color = _color;
        Surface.NewRange = () => (_position, Math.Min(_info.Duration, _position + (double)(DefaultDurationBox.Value ?? 3m)));
        Surface.AnnotationCreated += (_, a) =>
        {
            OnAnnotationsChanged();
            Commit();
            if (a.Tool == VideoTool.Text)
                Dispatcher.UIThread.Post(() =>
                {
                    TextEditBox.Focus();
                    TextEditBox.SelectAll();
                });
        };
        Surface.AnnotationSelected += (_, _) => OnSelectionChanged();
        Surface.AnnotationEdited += (_, _) => OnSelectionChanged();
        Surface.EditCompleted += (_, _) => Commit();

        Timeline.Annotations = _annotations;
        Timeline.Segments = _segments;
        Timeline.AnnotationClicked += (_, a) =>
        {
            // Clicar na barra leva o vídeo até o momento em que o elemento aparece
            StopPlayback();
            Surface.Selected = a;
            SeekTo(a.Start);
            OnSelectionChanged();
        };
        Timeline.AnnotationEdited += (_, _) => OnSelectionChanged();
        Timeline.EditCompleted += (_, _) => Commit();
        Timeline.Seeked += (_, _) =>
        {
            StopPlayback();
            SeekTo(Timeline.Position);
        };
        Timeline.TrimChanged += (_, _) =>
        {
            _trimStart = Timeline.Start;
            _trimEnd = Timeline.End;
            UpdateTrimText();
        };
        Timeline.SetRange(info.Duration, 0, info.Duration);

        AnnDurationBox.ValueChanged += (_, _) =>
        {
            if (_syncing || Surface.Selected is not { } a || AnnDurationBox.Value is not { } v)
                return;
            a.End = Math.Min(_info.Duration, a.Start + (double)v);
            OnAnnotationsChanged();
            Commit();
        };

        TextEditBox.TextChanged += (_, _) =>
        {
            if (_syncing || Surface.Selected is not { Tool: VideoTool.Text } a)
                return;
            a.Text = TextEditBox.Text ?? "";
            Surface.InvalidateVisual();
        };
        TextEditBox.LostFocus += (_, _) => Commit();
        TextEditBox.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                Surface.Focus();
                e.Handled = true;
            }
        };

        BuildTools();
        BuildSwatches();
        SelectTool(_tool);

        ThicknessSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || _syncing)
                return;
            Surface.Thickness = ThicknessSlider.Value * _factor;
            if (Surface.Selected is { IsDrawing: true } a)
            {
                a.Thickness = Surface.Thickness;
                Surface.InvalidateVisual();
            }
        };
        ThicknessSlider.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (Surface.Selected is { IsDrawing: true })
                Commit();
        }, RoutingStrategies.Bubble | RoutingStrategies.Tunnel, handledEventsToo: true);

        RangeButton.Click += (_, _) => ToggleRangeMode();
        Timeline.RangeChanged += (_, _) => UpdateRangePanel();
        RangeSpeedCombo.SelectionChanged += (_, _) =>
        {
            if (_syncing)
                return;
            var v = Speeds[Math.Clamp(RangeSpeedCombo.SelectedIndex, 0, Speeds.Length - 1)];
            ApplyToRange(seg => { seg.Removed = false; seg.Speed = v; });
        };
        RemoveRangeButton.Click += (_, _) => ApplyToRange(seg => seg.Removed = true);
        RestoreRangeButton.Click += (_, _) => ApplyToRange(seg => { seg.Removed = false; seg.Speed = 1; });
        ClearRangeButton.Click += (_, _) => Timeline.ClearRange();

        // Trechos de velocidade já aplicados: arrastar move, bordas mudam a duração
        Timeline.SpeedEditStarted += (_, _) => _speedBase = _segments.Select(s => s.Clone()).ToList();
        Timeline.SpeedEdited += (_, e) => MoveSpeedRun(e);
        Timeline.SpeedEditCompleted += (_, changed) =>
        {
            _speedBase = null;
            if (changed)
                Commit();
            else
                StatusText.Text = "Arraste o rótulo para mover o trecho · puxe as bordas para mudar a duração";
        };

        PlayButton.Click += (_, _) => TogglePlay();
        UndoButton.Click += (_, _) => Undo();
        RedoButton.Click += (_, _) => Redo();
        DeleteButton.Click += (_, _) => DeleteSelected();
        ExportButton.Click += async (_, _) => await ExportAsync();
        OpenFolderButton.Click += (_, _) =>
        {
            if (_savedPath is { } saved)
                OpenFolder(saved);
        };
        CancelButton.Click += (_, _) => _export?.Cancel();

        // Descartar: só para o vídeo que acabou de ser gravado (não apaga arquivos abertos à mão)
        DiscardButton.IsVisible = fromRecording;
        DiscardButton.Click += (_, _) => Discard();
        _discardTimer.Tick += (_, _) => DisarmDiscard();

        // Formato inicial: o mesmo do vídeo gravado
        FormatCombo.SelectedIndex = Path.GetExtension(path).ToLowerInvariant() switch { ".webm" => 1, ".gif" => 2, _ => 0 };
        MuteCheck.IsVisible = info.HasAudio;

        // Botões não roubam o foco: Espaço e as setas devem chegar à janela
        foreach (var b in this.GetLogicalDescendants().OfType<Button>())
            b.Focusable = false;

        Commit(); // estado inicial do histórico
        UpdateTrimText();
        UpdateTime();
        OnSelectionChanged();
        Opened += (_, _) =>
        {
            SeekTo(0);
            _ = LoadThumbnailsAsync();
        };
        Closed += (_, _) =>
        {
            StopPlayback();
            _export?.Cancel();
            Surface.Frame = null;
            Timeline.Thumbs = null;
        };
    }

    // ───────────── Ferramentas ─────────────

    private void BuildTools()
    {
        _toolButtons.AddRange([(null, SelectButton), (VideoTool.Pen, PenButton), (VideoTool.Rectangle, RectButton),
            (VideoTool.Arrow, ArrowButton), (VideoTool.Text, TextButton), (VideoTool.Blur, BlurButton),
            (VideoTool.Pixelate, PixelateButton)]);
        foreach (var (tool, button) in _toolButtons)
        {
            var t = tool;
            button.Click += (_, _) => SelectTool(t);
        }
    }

    private void SelectTool(VideoTool? tool)
    {
        _tool = tool;
        Surface.Tool = tool;
        foreach (var (t, button) in _toolButtons)
            button.Classes.Set("selected", t == tool);
        Surface.Cursor = new Cursor(tool is null ? StandardCursorType.Arrow : tool == VideoTool.Text ? StandardCursorType.Ibeam : StandardCursorType.Cross);
    }

    private void BuildSwatches()
    {
        foreach (var color in Palette)
        {
            var button = new Button
            {
                Classes = { "swatch" },
                Focusable = false,
                Content = new Border { Classes = { "ring" }, Child = new Ellipse { Fill = new SolidColorBrush(color) } },
            };
            button.Classes.Set("selected", color == _color);
            button.Click += (_, _) =>
            {
                _color = color;
                Surface.Color = color;
                HighlightSwatch(color);
                if (Surface.Selected is { IsDrawing: true } a)
                {
                    a.Color = color; // com algo selecionado, a cor vale para ele
                    Surface.InvalidateVisual();
                    Commit();
                }
                else if (_tool is null)
                {
                    SelectTool(VideoTool.Pen);
                }
            };
            Swatches.Children.Add(button);
        }
    }

    private void HighlightSwatch(Color color)
    {
        var i = 0;
        foreach (var child in Swatches.Children)
            ((Button)child).Classes.Set("selected", Palette[i++] == color);
    }

    // ───────────── Anotações, trechos e histórico ─────────────

    private void OnAnnotationsChanged()
    {
        Timeline.Selected = Surface.Selected;
        Timeline.RefreshLayout();
        Surface.InvalidateVisual();
        OnSelectionChanged();
        UpdateTrimText();
    }

    private void OnSelectionChanged()
    {
        var a = Surface.Selected;
        Timeline.Selected = a;
        Timeline.InvalidateVisual();
        DeleteButton.IsEnabled = a is not null;
        SelectionButtons.IsVisible = a is not null;
        TextEditBox.IsVisible = a is { Tool: VideoTool.Text };

        if (a is not null)
        {
            _syncing = true;
            AnnDurationBox.Value = (decimal)Math.Round(a.End - a.Start, 1);
            if (a.Tool == VideoTool.Text && TextEditBox.Text != a.Text)
                TextEditBox.Text = a.Text;
            if (a.IsDrawing)
            {
                ThicknessSlider.Value = Math.Clamp(a.Thickness / _factor, ThicknessSlider.Minimum, ThicknessSlider.Maximum);
                HighlightSwatch(a.Color);
            }
            _syncing = false;
        }

        SelectionText.Text = a is null
            ? (_annotations.Count == 0 ? "Escolha uma ferramenta e desenhe sobre o vídeo" : "")
            : $"{a.Label}: de {Format(a.Start)} até {Format(a.End)}";
        Surface.InvalidateVisual();
    }

    /// <summary>Guarda o estado atual (anotações, trechos e seleção) no histórico.</summary>
    private void Commit()
    {
        if (_historyIndex < _history.Count - 1)
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        _history.Add(new Snapshot([.. _annotations.Select(a => a.Clone())], [.. _segments.Select(s => s.Clone())],
            Surface.Selected is { } sel ? _annotations.IndexOf(sel) : -1));
        if (_history.Count > 200)
            _history.RemoveAt(0);
        _historyIndex = _history.Count - 1;
        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        UndoButton.IsEnabled = _historyIndex > 0;
        RedoButton.IsEnabled = _historyIndex < _history.Count - 1;
    }

    private void Undo()
    {
        if (_historyIndex <= 0)
            return;
        Restore(_history[--_historyIndex]);
    }

    private void Redo()
    {
        if (_historyIndex >= _history.Count - 1)
            return;
        Restore(_history[++_historyIndex]);
    }

    private void Restore(Snapshot s)
    {
        _annotations.Clear();
        _annotations.AddRange(s.Annotations.Select(a => a.Clone()));
        _segments.Clear();
        _segments.AddRange(s.Segments.Select(x => x.Clone()));
        Surface.Selected = s.Selected >= 0 && s.Selected < _annotations.Count ? _annotations[s.Selected] : null;
        UpdateHistoryButtons();
        OnAnnotationsChanged();
    }

    private void DeleteSelected()
    {
        if (Surface.Selected is not { } a)
            return;
        _annotations.Remove(a);
        Surface.Selected = null;
        OnAnnotationsChanged();
        Commit();
    }

    private void CopySelected() => _clipboard = Surface.Selected?.Clone();

    /// <summary>Cola a cópia no ponto atual, deslocada um pouco para não ficar por cima do original.</summary>
    private void Paste()
    {
        if (_clipboard is not { } src)
            return;
        var length = src.End - src.Start;
        var copy = src.Clone();
        copy.Start = Math.Min(_position, Math.Max(0, _info.Duration - 0.1));
        copy.End = Math.Min(_info.Duration, copy.Start + length);
        var offset = 24 * _factor;
        for (var i = 0; i < copy.Points.Count; i++)
            copy.Points[i] = new Point(copy.Points[i].X + offset, copy.Points[i].Y + offset);
        _annotations.Add(copy);
        _clipboard = copy.Clone();
        Surface.Selected = copy;
        OnAnnotationsChanged();
        Commit();
    }

    /// <summary>Divide o trecho que contém o instante em dois (sem efeito se já há uma divisão ali).</summary>
    private void SplitAt(double t)
    {
        var seg = _segments.FirstOrDefault(s => t > s.Start + 0.02 && t < s.End - 0.02);
        if (seg is null)
            return;
        _segments.Insert(_segments.IndexOf(seg) + 1, new Segment(t, seg.End, seg.Removed, seg.Speed));
        seg.End = t;
    }

    /// <summary>Muda a velocidade de [a, b], sem mexer nos trechos removidos.</summary>
    private void SetSpeed(double a, double b, double speed)
    {
        SplitAt(a);
        SplitAt(b);
        foreach (var s in _segments.Where(s => !s.Removed && s.Start >= a - 0.02 && s.End <= b + 0.02))
            s.Speed = speed;
    }

    /// <summary>
    /// Reposiciona um trecho de velocidade a partir do estado do início do arraste: o lugar antigo
    /// volta a 1× e o novo recebe a velocidade (sobrepondo o que houver ali). Assim, voltar o
    /// arraste devolve tudo como estava.
    /// </summary>
    private void MoveSpeedRun(TrimBar.SpeedEdit e)
    {
        if (_speedBase is null)
            return;
        _segments.Clear();
        _segments.AddRange(_speedBase.Select(s => s.Clone()));
        SetSpeed(e.From.Start, e.From.End, 1);
        SetSpeed(e.Start, e.End, e.From.Speed);
        MergeSegments();
        Timeline.InvalidateVisual();
        UpdateTrimText();
    }

    /// <summary>Junta trechos vizinhos que ficaram iguais (mesma velocidade e remoção).</summary>
    private void MergeSegments()
    {
        for (var i = _segments.Count - 1; i > 0; i--)
        {
            var a = _segments[i - 1];
            var b = _segments[i];
            if (a.Removed == b.Removed && Math.Abs(a.Speed - b.Speed) < 0.001)
            {
                a.End = b.End;
                _segments.RemoveAt(i);
            }
        }
    }

    // ───────────── Trecho selecionado ─────────────

    private void ToggleRangeMode()
    {
        var on = !Timeline.RangeMode;
        Timeline.RangeMode = on;
        RangeButton.Classes.Set("selected", on);
        if (!on)
            Timeline.ClearRange();
        else
            StatusText.Text = "Arraste na linha do tempo para marcar o trecho";
    }

    private void UpdateRangePanel()
    {
        if (Timeline.RangeStart is not { } a || Timeline.RangeEnd is not { } b)
        {
            RangeBorder.IsVisible = false;
            return;
        }
        RangeBorder.IsVisible = _export is null;
        RangeText.Text = $"Trecho {Format(a)} → {Format(b)}  ({(b - a).ToString("0.0", CultureInfo.InvariantCulture)} s)";

        // Mostra a velocidade atual do trecho, se for uma só
        var inside = _segments.Where(s => s.End > a + 0.001 && s.Start < b - 0.001).ToList();
        var speed = inside.Count > 0 && inside.All(s => Math.Abs(s.Speed - inside[0].Speed) < 0.001 && !s.Removed) ? inside[0].Speed : 1;
        var i = Array.FindIndex(Speeds, v => Math.Abs(v - speed) < 0.001);
        _syncing = true;
        RangeSpeedCombo.SelectedIndex = i >= 0 ? i : 2;
        _syncing = false;
    }

    /// <summary>Aplica a mudança só ao trecho selecionado: divide nas pontas e altera o que ficou dentro.</summary>
    private void ApplyToRange(Action<Segment> change)
    {
        if (Timeline.RangeStart is not { } a || Timeline.RangeEnd is not { } b || b - a < 0.05)
            return;

        var backup = _segments.Select(s => s.Clone()).ToList();
        SplitAt(a);
        SplitAt(b);
        foreach (var s in _segments.Where(s => s.Start >= a - 0.02 && s.End <= b + 0.02))
            change(s);
        MergeSegments();

        if (KeptRanges().Count == 0)
        {
            _segments.Clear();
            _segments.AddRange(backup);
            StatusText.Text = "Não dá para remover tudo: deixe pelo menos um trecho";
            return;
        }
        Timeline.InvalidateVisual();
        UpdateTrimText();
        Commit();
    }

    private void SplitAtPosition()
    {
        SplitAt(_position);
        Timeline.InvalidateVisual();
        UpdateTrimText();
        Commit();
    }

    /// <summary>Atalho X: remove (ou restaura) o trecho sob o ponto atual.</summary>
    private void ToggleRemoveAtPosition()
    {
        if (Timeline.HasRange)
        {
            ApplyToRange(seg => seg.Removed = true);
            return;
        }
        var seg = _segments.FirstOrDefault(s => _position >= s.Start && _position < s.End);
        if (seg is null)
            return;
        seg.Removed = !seg.Removed;
        if (KeptRanges().Count == 0)
        {
            seg.Removed = !seg.Removed;
            StatusText.Text = "Não dá para remover tudo: deixe pelo menos um trecho";
            return;
        }
        MergeSegments();
        Timeline.InvalidateVisual();
        UpdateTrimText();
        Commit();
    }

    /// <summary>Trechos que entram no arquivo: dentro do corte, não removidos, com a velocidade de cada um.</summary>
    private List<(double Start, double End, double Speed)> KeptRanges()
    {
        var list = new List<(double Start, double End, double Speed)>();
        foreach (var s in _segments.Where(s => !s.Removed))
        {
            var a = Math.Max(s.Start, _trimStart);
            var b = Math.Min(s.End, _trimEnd);
            if (b - a < 0.02)
                continue;
            if (list.Count > 0 && Math.Abs(list[^1].End - a) < 0.001 && Math.Abs(list[^1].Speed - s.Speed) < 0.001)
                list[^1] = (list[^1].Start, b, s.Speed);
            else
                list.Add((a, b, s.Speed));
        }
        return list;
    }

    // ───────────── Tempo e quadro atual ─────────────

    private void SeekTo(double t)
    {
        _position = Math.Clamp(t, 0, Math.Max(0, _info.Duration - 0.05));
        Surface.Time = _position;
        Timeline.SetPosition(_position);
        Surface.InvalidateVisual();
        UpdateTime();
        _wantedTime = _position;
        if (!_fetching)
            _ = FetchLoopAsync();
    }

    private void UpdateTime()
    {
        TimeText.Text = $"{Format(_position)} / {Format(_info.Duration)}";
    }

    private void UpdateTrimText()
    {
        var kept = KeptRanges();
        var total = kept.Sum(k => (k.End - k.Start) / k.Speed);
        var removed = _segments.Count(s => s.Removed);
        TrimText.Text = $"Exporta {Format(_trimStart)} → {Format(_trimEnd)}  ·  resultado {total.ToString("0.0", CultureInfo.InvariantCulture)} s" +
                        (removed > 0 ? $"  ·  {removed} trecho{(removed > 1 ? "s" : "")} removido{(removed > 1 ? "s" : "")}" : "");
    }

    public static string Format(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 100}";
    }

    /// <summary>Busca o quadro do instante pedido; se o usuário mexer de novo no meio, busca o mais recente.</summary>
    private async Task FetchLoopAsync()
    {
        _fetching = true;
        try
        {
            while (_wantedTime >= 0)
            {
                var t = _wantedTime;
                _wantedTime = -1;
                var bytes = await RunFrameAsync(t);
                if (bytes is { Length: > 0 } && _wantedTime < 0 && _play is null)
                {
                    using var ms = new MemoryStream(bytes);
                    Surface.Frame = new Bitmap(ms);
                }
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Não foi possível ler o quadro: {ex.Message}";
        }
        finally
        {
            _fetching = false;
        }
    }

    private async Task<byte[]?> RunFrameAsync(double t)
    {
        var psi = FfmpegStart(["-hide_banner", "-loglevel", "error", "-ss", t.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", _path, "-an", "-sn", "-frames:v", "1", "-f", "image2pipe", "-c:v", "png", "-"]);
        using var process = Process.Start(psi);
        if (process is null)
            return null;
        _ = process.StandardError.ReadToEndAsync();
        using var ms = new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(ms);
        await process.WaitForExitAsync();
        return ms.ToArray();
    }

    /// <summary>Faixa de miniaturas da timeline: uns 30 quadros espalhados pelo vídeo, numa imagem só.</summary>
    private async Task LoadThumbnailsAsync()
    {
        try
        {
            var n = Timeline.ThumbCount;
            var psi = FfmpegStart(["-hide_banner", "-loglevel", "error", "-i", _path, "-an", "-sn",
                "-vf", $"fps={(n / Math.Max(0.5, _info.Duration)).ToString("0.######", CultureInfo.InvariantCulture)},scale=-2:52,tile={n}x1",
                "-frames:v", "1", "-f", "image2pipe", "-c:v", "png", "-"]);
            using var process = Process.Start(psi);
            if (process is null)
                return;
            _ = process.StandardError.ReadToEndAsync();
            using var ms = new MemoryStream();
            await process.StandardOutput.BaseStream.CopyToAsync(ms);
            await process.WaitForExitAsync();
            if (ms.Length > 0)
            {
                ms.Position = 0;
                Timeline.Thumbs = new Bitmap(ms);
            }
        }
        catch (Exception)
        {
            // sem miniaturas: a timeline funciona do mesmo jeito
        }
    }

    private static ProcessStartInfo FfmpegStart(IEnumerable<string> args, string? exe = null)
    {
        var psi = new ProcessStartInfo(exe ?? ScreenRecorder.FindFfmpeg() ?? "ffmpeg")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>ffplay (vem junto com o ffmpeg) toca o som durante a reprodução; sem ele, fica mudo.</summary>
    private static string? FindFfplay()
    {
        var ffmpeg = ScreenRecorder.FindFfmpeg();
        var exe = OperatingSystem.IsWindows() ? "ffplay.exe" : "ffplay";
        if (ffmpeg is not null && Path.GetDirectoryName(ffmpeg) is { Length: > 0 } dir && File.Exists(Path.Combine(dir, exe)))
            return Path.Combine(dir, exe);
        return null;
    }

    // ───────────── Reprodução ─────────────

    private void TogglePlay()
    {
        if (_play is not null)
        {
            StopPlayback();
            SeekTo(_position);
            return;
        }

        // Começa do início do corte se o ponto atual está fora dele
        var from = _position < _trimStart || _position >= _trimEnd - 0.05 ? _trimStart : _position;
        _play = new CancellationTokenSource();
        Surface.Playing = true;
        PlayIcon.Data = Geometry.Parse("M8 5 V19 M16 5 V19");
        _ = PlayLoopAsync(from, _play);
    }

    private void StopPlayback()
    {
        if (_play is null)
            return;
        _play.Cancel();
        _play = null;
        Surface.Playing = false;
        Surface.InvalidateVisual();
        PlayIcon.Data = Geometry.Parse("M7 4 L19 12 L7 20 Z");
    }

    /// <summary>Reproduz pulando os trechos removidos; cada trecho mantido é uma execução do ffmpeg.</summary>
    private async Task PlayLoopAsync(double from, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            var t = from;
            while (!ct.IsCancellationRequested)
            {
                // Pula trechos removidos
                var moved = true;
                while (moved)
                {
                    moved = false;
                    foreach (var s in _segments)
                        if (s.Removed && t >= s.Start && t < s.End)
                        {
                            t = s.End;
                            moved = true;
                        }
                }
                if (t >= _trimEnd - 0.02)
                    break;

                // Cada execução vai até a próxima divisão (a velocidade pode mudar ali)
                var until = _trimEnd;
                foreach (var s in _segments)
                    if (s.Start > t + 0.001 && s.Start < until)
                        until = s.Start;
                var current = _segments.FirstOrDefault(s => t >= s.Start && t < s.End);
                var rate = current?.Speed ?? 1;

                await PlayRangeAsync(t, until, rate, ct);
                t = until;
            }
        }
        catch (OperationCanceledException)
        {
            // pausado
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Erro na reprodução: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_play, cts))
            {
                _play = null;
                Surface.Playing = false;
                Surface.InvalidateVisual();
                PlayIcon.Data = Geometry.Parse("M7 4 L19 12 L7 20 Z");
                if (_position >= _trimEnd - 0.1)
                    SeekTo(_trimEnd - 0.05);
            }
        }
    }

    /// <summary>
    /// Mostra os quadros de [from, until) decodificados em JPEG (ffmpeg → pipe) no ritmo do relógio;
    /// o som vem do ffplay, iniciado junto.
    /// </summary>
    private async Task PlayRangeAsync(double from, double until, double rate, CancellationToken ct)
    {
        // Quadros por segundo do original que são lidos: o ritmo na tela é fps × velocidade, limitado a ~30
        var fps = (int)Math.Clamp(Math.Round(30 / rate), 6, Math.Max(6, _info.Fps));
        var inv = CultureInfo.InvariantCulture;
        Process? process = null;
        Process? audio = null;
        Process? decoder = null;
        try
        {
            var psi = FfmpegStart(["-hide_banner", "-loglevel", "error", "-ss", from.ToString("0.###", inv),
                "-i", _path, "-an", "-sn", "-vf", $"fps={fps},scale=-2:'min(ih,720)'", "-q:v", "5",
                "-f", "image2pipe", "-c:v", "mjpeg", "-"]);
            process = Process.Start(psi);
            if (process is null)
                return;
            _ = process.StandardError.ReadToEndAsync();

            // Som: o ffmpeg decodifica a partir do ponto certo e entrega ao ffplay por pipe
            // (o -ss do ffplay não é confiável: o som recomeçava do zero)
            if (_info.HasAudio && MuteCheck.IsChecked != true && FindFfplay() is { } ffplay)
            {
                try
                {
                    decoder = Process.Start(FfmpegStart(["-hide_banner", "-loglevel", "error", "-ss", from.ToString("0.###", inv),
                        "-i", _path, "-vn", "-sn", .. TempoArgs(rate), "-c:a", "pcm_s16le", "-f", "wav", "-"]));
                    var player = FfmpegStart(["-nodisp", "-autoexit", "-loglevel", "quiet", "-i", "pipe:0"], ffplay);
                    player.RedirectStandardInput = true;
                    audio = Process.Start(player);
                    if (decoder is not null && audio is not null)
                    {
                        _ = decoder.StandardError.ReadToEndAsync();
                        _ = audio.StandardOutput.ReadToEndAsync();
                        _ = audio.StandardError.ReadToEndAsync();
                        var pipeFrom = decoder.StandardOutput.BaseStream;
                        var pipeTo = audio.StandardInput.BaseStream;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await pipeFrom.CopyToAsync(pipeTo);
                                pipeTo.Close();
                            }
                            catch (Exception)
                            {
                                // o som foi encerrado (pausa ou fim do trecho)
                            }
                        });
                    }
                }
                catch (Exception)
                {
                    audio = null; // sem som, só imagem
                }
            }

            var stream = process.StandardOutput.BaseStream;
            var buffer = new byte[1 << 20];
            var length = 0;
            var index = 0;
            var clock = Stopwatch.StartNew();

            while (!ct.IsCancellationRequested)
            {
                if (length == buffer.Length)
                    Array.Resize(ref buffer, buffer.Length * 2);
                var n = await stream.ReadAsync(buffer.AsMemory(length), ct);
                if (n == 0)
                    break;
                length += n;

                while (Mjpeg.TryTake(buffer, ref length, out var jpeg))
                {
                    var t = from + index / (double)fps;
                    var wait = index / (double)fps / rate - clock.Elapsed.TotalSeconds;
                    if (wait > 0.002)
                        await Task.Delay(TimeSpan.FromSeconds(wait), ct);
                    if (t >= until)
                        return;

                    using (var ms = new MemoryStream(jpeg))
                        Surface.Frame = new Bitmap(ms);
                    _position = t;
                    Surface.Time = t;
                    Timeline.SetPosition(t);
                    UpdateTime();
                    index++;
                }
            }
        }
        finally
        {
            foreach (var p in new[] { process, audio, decoder })
            {
                try { if (p is { HasExited: false }) p.Kill(true); } catch { /* já encerrou */ }
                p?.Dispose();
            }
        }
    }

    /// <summary>Argumentos do ffplay para tocar o som na velocidade pedida.</summary>
    private static string[] TempoArgs(double rate)
    {
        if (Math.Abs(rate - 1) < 0.001)
            return [];
        var chain = new List<string>();
        var rest = rate;
        while (rest > 2.0001) { chain.Add("atempo=2"); rest /= 2; }
        while (rest < 0.4999) { chain.Add("atempo=0.5"); rest /= 0.5; }
        chain.Add($"atempo={rest.ToString("0.###", CultureInfo.InvariantCulture)}");
        return ["-af", string.Join(",", chain)];
    }

    // ───────────── Exportação ─────────────

    private RecordFormat SelectedFormat => FormatCombo.SelectedIndex switch
    {
        1 => RecordFormat.WebM,
        2 => RecordFormat.Gif,
        _ => RecordFormat.Mp4,
    };

    private ExportOptions CurrentOptions() => new(SelectedFormat,
        Heights[Math.Clamp(SizeCombo.SelectedIndex, 0, Heights.Length - 1)],
        Math.Clamp(QualityCombo.SelectedIndex, 0, 2),
        1.0, // a velocidade agora é por trecho (painel do trecho selecionado)
        MuteCheck.IsChecked == true);

    private async Task<string?> ExportAsync(ExportOptions? overrideOptions = null)
    {
        if (_export is not null || string.IsNullOrEmpty(_path))
            return null;
        StopPlayback();

        var options = overrideOptions ?? CurrentOptions();
        var kept = KeptRanges();
        if (kept.Count == 0)
        {
            StatusText.Text = "Nada para exportar: o corte não tem nenhum trecho";
            return null;
        }

        var output = VideoExporter.SuggestOutput(_path, options.Format);
        _export = new CancellationTokenSource();
        ShowExportOverlay(options);

        var progress = new Progress<double>(v =>
        {
            if (_export is null)
                return; // atualização atrasada, depois do fim
            v = Math.Clamp(v, 0, 1);
            Ring.Value = v;
            RingText.Text = $"{(int)(v * 100)}%";
        });

        string? error;
        try
        {
            error = await VideoExporter.ExportAsync(_path, output, _info, _trimStart, _trimEnd, kept, _annotations,
                options, progress, _export.Token);
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        _export.Dispose();
        _export = null;
        var ok = error is null && File.Exists(output);
        if (ok)
        {
            // Completa o anel e mostra o ✓ por um instante antes de voltar ao editor
            Ring.Done = true;
            RingText.Text = "";
            ExportLabel.Text = "Pronto";
            CancelButton.IsVisible = false;
            await Task.Delay(700);
        }
        await HideExportOverlayAsync();

        if (ok)
        {
            StatusText.Text = $"Salvo: {output}";
            _savedPath = output;
            OpenFolderButton.IsVisible = true;
            SystemIntegration.Notify("Vídeo editado salvo", output, revealPath: output);
            return output;
        }

        try { if (File.Exists(output)) File.Delete(output); } catch { /* arquivo parcial */ }
        StatusText.Text = error == "Cancelado" ? "Exportação cancelada" : $"Falhou: {Truncate(error)}";
        if (Environment.GetEnvironmentVariable("LENOSHOT_DEBUG") == "1")
            Console.Error.WriteLine($"[LenoShot] exportação falhou: {error}");
        return null;
    }

    // ───────────── Descartar ─────────────

    /// <summary>1º clique arma ("Confirmar descarte" por 3 s); 2º fecha o editor e apaga a gravação.</summary>
    private void Discard()
    {
        if (!_discardArmed)
        {
            _discardArmed = true;
            DiscardButton.Content = "Confirmar descarte";
            DiscardButton.Classes.Set("danger", true);
            _discardTimer.Start();
            return;
        }

        DisarmDiscard();
        var path = _path;
        StopPlayback();
        Close(); // o Closed para a reprodução e solta o quadro atual
        _ = DeleteRecordingAsync(path);
    }

    private void DisarmDiscard()
    {
        _discardTimer.Stop();
        _discardArmed = false;
        DiscardButton.Content = "Descartar";
        DiscardButton.Classes.Set("danger", false);
    }

    /// <summary>Apaga o arquivo; tenta algumas vezes porque o ffmpeg da prévia pode ainda estar com ele aberto.</summary>
    private static async Task DeleteRecordingAsync(string path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                SystemIntegration.Notify("Gravação descartada", Path.GetFileName(path));
                return;
            }
            catch (IOException) { await Task.Delay(300); }
            catch (UnauthorizedAccessException) { await Task.Delay(300); }
        }
        SystemIntegration.Notify("Não foi possível apagar a gravação", path, revealPath: path);
    }

    private static string Truncate(string? text) =>
        string.IsNullOrWhiteSpace(text) ? "erro desconhecido" : text.Length > 200 ? text[^200..] : text;

    private string? _savedPath;

    private static void OpenFolder(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
            else
                _ = SystemIntegration.RevealInFolderAsync(path);
        }
        catch { /* sem gerenciador de arquivos */ }
    }

    /// <summary>Durante a exportação o editor fica escurecido por baixo do anel de andamento.</summary>
    private void ShowExportOverlay(ExportOptions options)
    {
        OpenFolderButton.IsVisible = false;
        StatusText.Text = "";
        Ring.Reset();
        RingText.Text = "";
        CancelButton.IsVisible = true;

        var format = options.Format switch { RecordFormat.WebM => "WebM", RecordFormat.Gif => "GIF", _ => "MP4" };
        ExportLabel.Text = options.MaxHeight > 0 ? $"Exportando {format} · {options.MaxHeight}p" : $"Exportando {format}";

        ExportOverlay.IsVisible = true;
        ExportOverlay.Opacity = 1;
    }

    private async Task HideExportOverlayAsync()
    {
        ExportOverlay.Opacity = 0;
        await Task.Delay(160); // deixa o fade terminar
        if (_export is null)
            ExportOverlay.IsVisible = false;
    }

    // ───────────── Teclado ─────────────

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // Exportando: o editor fica bloqueado; Esc cancela
        if (ExportOverlay.IsVisible)
        {
            if (e.Key == Key.Escape)
                _export?.Cancel();
            e.Handled = true;
            return;
        }

        // Digitando em um campo (texto, números): as teclas são dele
        if (FocusManager?.GetFocusedElement() is TextBox)
            return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var step = 1.0 / Math.Max(1, _info.Fps);
        switch (e.Key)
        {
            case Key.Space:
                TogglePlay();
                break;
            case Key.Left:
                StopPlayback();
                SeekTo(_position - (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : step));
                break;
            case Key.Right:
                StopPlayback();
                SeekTo(_position + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : step));
                break;
            case Key.Delete or Key.Back:
                if (Surface.Selected is null && Timeline.HasRange)
                    ApplyToRange(seg => seg.Removed = true);
                else
                    DeleteSelected();
                break;
            case Key.Z when ctrl && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
            case Key.Y when ctrl:
                Redo();
                break;
            case Key.Z when ctrl:
                Undo();
                break;
            case Key.C when ctrl:
                CopySelected();
                break;
            case Key.V when ctrl:
                Paste();
                break;
            case Key.D when ctrl:
                CopySelected();
                Paste();
                break;
            case Key.Escape:
                if (Timeline.RangeMode)
                    ToggleRangeMode();
                else
                    Close();
                break;
            case Key.V when !ctrl: SelectTool(null); break;
            case Key.P when !ctrl: SelectTool(VideoTool.Pen); break;
            case Key.R when !ctrl: SelectTool(VideoTool.Rectangle); break;
            case Key.A when !ctrl: SelectTool(VideoTool.Arrow); break;
            case Key.T when !ctrl: SelectTool(VideoTool.Text); break;
            case Key.B when !ctrl: SelectTool(VideoTool.Blur); break;
            case Key.M when !ctrl: SelectTool(VideoTool.Pixelate); break;
            case Key.S when !ctrl: SplitAtPosition(); break;
            case Key.X when !ctrl: ToggleRemoveAtPosition(); break;
            default:
                return;
        }
        e.Handled = true;
    }
}
