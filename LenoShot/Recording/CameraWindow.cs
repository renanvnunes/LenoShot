using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LenoShot.Capture;
using LenoShot.Scroll;
using LenoShot.Services;

namespace LenoShot.Recording;

/// <summary>
/// A câmera sobre a tela, dentro da área gravada (por isso entra no vídeo). Arraste para mudar de lugar,
/// a roda do mouse muda o tamanho e o duplo clique alterna entre retângulo arredondado e círculo.
/// A câmera só fica ligada enquanto a janela está visível.
/// </summary>
public sealed class CameraWindow : FloatingWindow
{
    public const int MinWidthPx = 120;
    public const int MaxWidthPx = 720;

    private readonly Border _frame;
    private readonly Border _ring;
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    private readonly PixelRect _monitor;
    private readonly double _scaling;
    private Process? _process;
    private CancellationTokenSource? _cts;
    private bool _posted;

    private bool _dragging;
    private PixelPoint _dragPointerStart;
    private PixelPoint _dragWindowStart;

    private int _widthPx;
    private bool _circle;

    /// <summary>Tamanho ou forma mudou (para salvar nas preferências).</summary>
    public event EventHandler? AppearanceChanged;

    /// <summary>A câmera não abriu (ocupada, sem permissão…).</summary>
    public event EventHandler<string>? Failed;

    public int WidthPx => _widthPx;
    public bool IsCircle => _circle;
    /// <summary>Espessura atual do anel colorido em volta da câmera, em pixels.</summary>
    public int RingThickness { get; private set; } = 3;

    /// <summary>Espessura da borda colorida (0 a 12; 0 = sem borda).</summary>
    public void SetBorder(int thickness)
    {
        RingThickness = Math.Clamp(thickness, 0, 12);
        _ring.BorderThickness = new Thickness(RingThickness);
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public CameraWindow(PixelRect monitor, double scaling, int widthPx, bool circle)
    {
        _monitor = monitor;
        _scaling = scaling;
        _widthPx = Math.Clamp(widthPx, MinWidthPx, MaxWidthPx);
        _circle = circle;

        Title = "LenoShot — câmera";
        // Janela opaca recortada na forma escolhida: aparece em qualquer ambiente (com ou sem compositor)
        Background = Brushes.Black;
        ShowActivated = false;
        UseOverrideRedirect(); // o GNOME não pode reposicionar a câmera

        // A borda é uma camada por cima da imagem (no círculo, a borda do próprio Border sumia)
        _ring = new Border
        {
            BorderBrush = new SolidColorBrush(AccentTheme.Color),
            BorderThickness = new Thickness(3),
            IsHitTestVisible = false,
        };
        _frame = new Border
        {
            ClipToBounds = true,
            Background = Brushes.Black,
            Child = new Grid { Children = { _image, _ring } },
            Cursor = new Cursor(StandardCursorType.SizeAll),
        };
        Content = _frame;
        ApplyShape();
        Opened += (_, _) => ApplyShape();

        // Arrasta pela imagem; usa a posição global do mouse (a janela anda junto com o ponteiro)
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            _dragging = true;
            _dragPointerStart = PointerInput.GetPointer();
            _dragWindowStart = CurrentRect.Position;
            e.Pointer.Capture(this);
        });
        AddHandler(PointerMovedEvent, (_, _) =>
        {
            if (!_dragging)
                return;
            var delta = PointerInput.GetPointer() - _dragPointerStart;
            MoveTo(Clamp(_dragWindowStart + delta, CurrentRect.Size));
        });
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!_dragging)
                return;
            _dragging = false;
            e.Pointer.Capture(null);
        });
        PointerWheelChanged += (_, e) =>
        {
            ResizeTo(_widthPx + (e.Delta.Y > 0 ? 20 : -20));
            e.Handled = true;
        };
        DoubleTapped += (_, _) =>
        {
            SetCircle(!_circle);
        };
    }

    private PixelSize SizeInPixels => new(_widthPx, _circle ? _widthPx : _widthPx * 3 / 4);

    private void ApplyShape()
    {
        var size = SizeInPixels;
        _frame.CornerRadius = _ring.CornerRadius = _circle ? new CornerRadius(size.Width / _scaling / 2) : new CornerRadius(14);
        var rect = new PixelRect(CurrentRect.Position, size);
        PlaceAt(rect, _scaling);
        if (TryGetPlatformHandle() is { } handle)
            PlatformWindow.SetShape(handle.Handle, size.Width, size.Height, _circle, (int)(14 * _scaling));
    }

    /// <summary>Troca entre círculo e retângulo arredondado.</summary>
    public void SetCircle(bool circle)
    {
        if (_circle == circle)
            return;
        _circle = circle;
        ApplyShape();
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ResizeTo(int widthPx)
    {
        var width = Math.Clamp(widthPx, MinWidthPx, MaxWidthPx);
        if (width == _widthPx)
            return;
        _widthPx = width;
        ApplyShape();
        MoveTo(Clamp(CurrentRect.Position, CurrentRect.Size));
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private PixelPoint Clamp(PixelPoint p, PixelSize size) => new(
        Math.Clamp(p.X, _monitor.X, Math.Max(_monitor.X, _monitor.Right - size.Width)),
        Math.Clamp(p.Y, _monitor.Y, Math.Max(_monitor.Y, _monitor.Bottom - size.Height)));

    /// <summary>Posição inicial: canto inferior direito da área.</summary>
    public void PlaceInCorner(PixelRect area)
    {
        var size = SizeInPixels;
        var margin = (int)(24 * _scaling);
        PlaceAt(new PixelRect(Clamp(new PixelPoint(area.Right - size.Width - margin, area.Y + margin), size), size), _scaling);
    }

    /// <summary>Mostra a câmera e a liga.</summary>
    public async Task OpenAsync(CameraSource.Device device)
    {
        if (!IsVisible)
            Show();
        await StartStreamAsync(device);
    }

    /// <summary>Esconde a câmera e a desliga.</summary>
    public void CloseCamera()
    {
        StopStream();
        if (IsVisible)
            Hide();
    }

    private async Task StartStreamAsync(CameraSource.Device device)
    {
        StopStream();
        var cts = _cts = new CancellationTokenSource();
        var frames = 0;
        // Primeiro tenta 640×480 a 30 quadros; se a câmera recusar, deixa o formato dela
        foreach (var withSize in new[] { true, false })
        {
            var process = CameraSource.Open(device, withSize);
            if (process is null)
                break;
            _process = process;
            var errors = process.StandardError.ReadToEndAsync();
            frames = await ReadFramesAsync(process, cts.Token);
            if (cts.IsCancellationRequested)
                return;
            if (frames > 0)
                break;
            try { if (!process.HasExited) process.Kill(true); } catch { /* já encerrou */ }
            if (!withSize)
            {
                var text = (await errors).Trim();
                Failed?.Invoke(this, string.IsNullOrEmpty(text) ? "Não foi possível abrir a câmera" : text[^Math.Min(text.Length, 160)..]);
            }
        }
    }

    private async Task<int> ReadFramesAsync(Process process, CancellationToken ct)
    {
        var count = 0;
        try
        {
            var stream = process.StandardOutput.BaseStream;
            var buffer = new byte[1 << 20];
            var length = 0;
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
                    count++;
                    Show(jpeg);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // desligada
        }
        catch (Exception)
        {
            // o ffmpeg foi encerrado
        }
        return count;
    }

    /// <summary>Decodifica fora da interface; se ela ainda não mostrou o quadro anterior, este é descartado.</summary>
    private void Show(byte[] jpeg)
    {
        if (_posted)
            return;
        Bitmap bitmap;
        try
        {
            using var ms = new MemoryStream(jpeg);
            bitmap = new Bitmap(ms);
        }
        catch (Exception)
        {
            return; // quadro corrompido
        }
        _posted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _posted = false;
            if (!IsVisible)
            {
                bitmap.Dispose();
                return;
            }
            var old = _image.Source as Bitmap;
            _image.Source = bitmap;
            old?.Dispose();
        });
    }

    private void StopStream()
    {
        _cts?.Cancel();
        _cts = null;
        var process = _process;
        _process = null;
        try { if (process is { HasExited: false }) process.Kill(true); } catch { /* já encerrou */ }
        process?.Dispose();
    }

    protected override void OnClosed(EventArgs e)
    {
        StopStream();
        base.OnClosed(e);
    }
}
