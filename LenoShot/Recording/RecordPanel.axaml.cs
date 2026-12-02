using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LenoShot.Capture;
using LenoShot.Scroll;

namespace LenoShot.Recording;

/// <summary>Painel de controle da gravação: opções de áudio antes de começar; pausar e parar durante.</summary>
public partial class RecordPanel : FloatingWindow
{
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#FF453A"));
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFD60A"));

    public event EventHandler? StartRequested;
    public event EventHandler? CancelRequested;
    public event EventHandler? PauseToggled;
    public event EventHandler? StopRequested;
    public event EventHandler? DrawToggled;
    public event EventHandler? ZoomToggled;
    public event EventHandler? CameraToggled;
    /// <summary>"✕": fechar o painel e voltar para a bolinha.</summary>
    public event EventHandler? CollapseRequested;
    public event EventHandler? QualityChanged;
    public event EventHandler? FormatChanged;
    public event EventHandler? DiscardRequested;
    /// <summary>Microfone ligado/desligado ou trocado (vale antes e durante a gravação).</summary>
    public event EventHandler? MicChanged;
    public event EventHandler<int>? MicVolumeChanged;
    public event EventHandler<string?>? CameraSelected;
    public event EventHandler<bool>? CameraShapeChanged;
    public event EventHandler<int>? CameraBorderChanged;
    /// <summary>Um menu (câmera ou microfone) vai abrir: quem usa o painel preenche a lista.</summary>
    public event EventHandler? CameraMenuOpening;
    public event EventHandler? MicMenuOpening;

    /// <summary>Algum menu (câmera ou microfone) está aberto: o painel não deve sumir nem ser tocado.</summary>
    public bool IsMenuOpen { get; private set; }

    /// <summary>O painel está sendo arrastado agora.</summary>
    public bool IsDragging => _dragging;
    public string? MicDevice { get; private set; }
    public int MicVolume { get; private set; } = 100;
    private bool _populating;
    private List<CameraSource.Device> _cameras = [];
    private List<AudioDevices.Mic> _mics = [];

    /// <summary>Alturas oferecidas (0 = original), na ordem em que o botão alterna.</summary>
    public static readonly int[] QualityOptions = [0, 1080, 720, 480];

    /// <summary>Altura máxima escolhida para o vídeo (0 = tamanho original da área).</summary>
    public int QualityHeight { get; private set; }

    /// <summary>Disparado quando o usuário termina de arrastar o painel (nova posição em pixels).</summary>
    public event EventHandler<PixelRect>? Moved;

    private bool _dragging;
    private PixelPoint _dragPointerStart;
    private PixelPoint _dragWindowStart;

    /// <summary>Formatos oferecidos, na ordem em que o botão alterna.</summary>
    public static readonly RecordFormat[] FormatOptions = [RecordFormat.Mp4, RecordFormat.WebM, RecordFormat.Gif];

    public RecordFormat Format { get; private set; }

    // Descartar pede um segundo clique para confirmar (evita perder a gravação sem querer)
    private readonly Avalonia.Threading.DispatcherTimer _discardTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _discardArmed;

    private bool _micWanted;
    private bool _systemWanted;

    public bool MicEnabled { get; private set; }
    public bool SystemAudioEnabled { get; private set; }

    public RecordPanel()
    {
        InitializeComponent();
        UseOverrideRedirect(); // o GNOME não pode empurrar o painel para dentro da área gravada

        // Os menus (câmera/microfone) fecham junto com o painel
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && !IsVisible)
                CloseMenus();
        };

        StartButton.Click += (_, _) => StartRequested?.Invoke(this, EventArgs.Empty);
        CancelButton.Click += (_, _) => CancelRequested?.Invoke(this, EventArgs.Empty);
        PauseButton.Click += (_, _) => PauseToggled?.Invoke(this, EventArgs.Empty);
        StopButton.Click += (_, _) => StopRequested?.Invoke(this, EventArgs.Empty);
        DrawButton.Click += (_, _) => DrawToggled?.Invoke(this, EventArgs.Empty);
        ZoomButton.Click += (_, _) => ZoomToggled?.Invoke(this, EventArgs.Empty);
        CameraButton.Click += (_, _) => CameraToggled?.Invoke(this, EventArgs.Empty);
        CollapseButton.Click += (_, _) => CollapseRequested?.Invoke(this, EventArgs.Empty);
        DiscardButton.Click += (_, _) =>
        {
            if (_discardArmed)
            {
                DisarmDiscard();
                DiscardRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            _discardArmed = true;
            DiscardButton.Content = "Confirmar descarte";
            DiscardButton.Classes.Set("primary", true);
            _discardTimer.Start();
        };
        _discardTimer.Tick += (_, _) => DisarmDiscard();
        // Arrasta pelo fundo do painel. Botões tratam o próprio clique, então não iniciam o arraste.
        // Usa a posição global do mouse: a janela anda junto com o ponteiro, então a posição
        // relativa à janela não serve de referência.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || IsInsideComboBox(e.Source))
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
            var pointer = PointerInput.GetPointer();
            MoveTo(_dragWindowStart + (pointer - _dragPointerStart));
        });
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!_dragging)
                return;
            _dragging = false;
            e.Pointer.Capture(null);
            Moved?.Invoke(this, CurrentRect);
        });

        QualityCombo.SelectionChanged += (_, _) =>
        {
            if (QualityCombo.SelectedIndex < 0 || QualityOptions[QualityCombo.SelectedIndex] == QualityHeight)
                return;
            QualityHeight = QualityOptions[QualityCombo.SelectedIndex];
            QualityChanged?.Invoke(this, EventArgs.Empty);
        };
        FormatCombo.SelectionChanged += (_, _) =>
        {
            if (FormatCombo.SelectedIndex < 0 || FormatOptions[FormatCombo.SelectedIndex] == Format)
                return;
            SetFormat(FormatOptions[FormatCombo.SelectedIndex]);
            FormatChanged?.Invoke(this, EventArgs.Empty);
        };
        MicButton.Click += (_, _) =>
        {
            SetAudio(!MicEnabled, SystemAudioEnabled);
            MicChanged?.Invoke(this, EventArgs.Empty);
        };
        CameraMenuButton.Flyout!.Opened += (_, _) => { MicMenuButton.Flyout?.Hide(); IsMenuOpen = true; CameraMenuOpening?.Invoke(this, EventArgs.Empty); };
        CameraMenuButton.Flyout!.Closed += (_, _) => IsMenuOpen = false;
        MicMenuButton.Flyout!.Opened += (_, _) => { CameraMenuButton.Flyout?.Hide(); IsMenuOpen = true; MicMenuOpening?.Invoke(this, EventArgs.Empty); };
        MicMenuButton.Flyout!.Closed += (_, _) => IsMenuOpen = false;
        CameraMenuClose.Click += (_, _) => CameraMenuButton.Flyout?.Hide();
        MicMenuClose.Click += (_, _) => MicMenuButton.Flyout?.Hide();
        ShapeRectButton.Click += (_, _) => { SetCameraShape(false); CameraShapeChanged?.Invoke(this, false); };
        ShapeCircleButton.Click += (_, _) => { SetCameraShape(true); CameraShapeChanged?.Invoke(this, true); };
        CameraCombo.SelectionChanged += (_, _) =>
        {
            if (_populating || CameraCombo.SelectedIndex < 0 || CameraCombo.SelectedIndex >= _cameras.Count)
                return;
            CameraSelected?.Invoke(this, _cameras[CameraCombo.SelectedIndex].Id);
        };
        MicCombo.SelectionChanged += (_, _) =>
        {
            if (_populating || MicCombo.SelectedIndex < 0 || MicCombo.SelectedIndex >= _mics.Count)
                return;
            MicDevice = _mics[MicCombo.SelectedIndex].Id;
            // Escolher um microfone liga a gravação dele
            SetAudio(true, SystemAudioEnabled);
            MicChanged?.Invoke(this, EventArgs.Empty);
        };
        CameraBorderSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || _populating)
                return;
            var value = (int)Math.Round(CameraBorderSlider.Value);
            CameraBorderText.Text = value == 0 ? "sem borda" : value + " px";
            CameraBorderChanged?.Invoke(this, value);
        };
        MicVolumeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || _populating)
                return;
            MicVolume = (int)Math.Round(MicVolumeSlider.Value);
            MicVolumeText.Text = MicVolume + "%";
            MicVolumeChanged?.Invoke(this, MicVolume);
        };
        SystemButton.Click += (_, _) => SetAudio(MicEnabled, !SystemAudioEnabled);
    }

    private static bool IsInsideComboBox(object? source)
    {
        for (var v = source as Avalonia.Visual; v is not null; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v))
            if (v is Avalonia.Controls.ComboBox)
                return true;
        return false;
    }

    private void DisarmDiscard()
    {
        _discardTimer.Stop();
        _discardArmed = false;
        DiscardButton.Content = "Descartar";
        DiscardButton.Classes.Set("primary", false);
    }

    /// <summary>Escolhe o formato. GIF não tem som: os botões de áudio ficam desligados enquanto ele estiver escolhido.</summary>
    public void SetFormat(RecordFormat format)
    {
        Format = format;
        FormatCombo.SelectedIndex = Math.Max(0, Array.IndexOf(FormatOptions, format));
        var gif = format == RecordFormat.Gif;
        MicButton.IsEnabled = MicMenuButton.IsEnabled = SystemButton.IsEnabled = !gif;
        MicSplit.Opacity = gif ? 0.4 : 1;
        ApplyAudio();
    }

    public void SetQuality(int maxHeight)
    {
        QualityHeight = Array.IndexOf(QualityOptions, maxHeight) >= 0 ? maxHeight : 0;
        QualityCombo.SelectedIndex = Array.IndexOf(QualityOptions, QualityHeight);
    }

    /// <summary>Escolha de áudio do usuário (guardada mesmo com GIF, que grava sem som).</summary>
    public void SetAudio(bool mic, bool system)
    {
        _micWanted = mic;
        _systemWanted = system;
        ApplyAudio();
    }

    /// <summary>Áudio que será gravado de fato: o escolhido, ou nenhum no GIF.</summary>
    private void ApplyAudio()
    {
        var gif = Format == RecordFormat.Gif;
        MicEnabled = _micWanted && !gif;
        SystemAudioEnabled = _systemWanted && !gif;
        MicSplit.Classes.Set("on", MicEnabled);
        SystemButton.Classes.Set("primary", SystemAudioEnabled);
    }

    /// <summary>Escolha de áudio para salvar nas preferências (ignora o "sem som" do GIF).</summary>
    public bool MicWanted => _micWanted;
    public bool SystemAudioWanted => _systemWanted;

    public void SetReady(string detail)
    {
        Pulse.Fill = Red;
        StatusText.Text = "Pronto para gravar";
        DetailText.Text = detail;
    }

    /// <summary>Troca para os controles de gravação em andamento.</summary>
    /// <summary>Fecha os menus de câmera e microfone (e não deixa o painel achar que ainda há menu aberto).</summary>
    public void CloseMenus()
    {
        CameraMenuButton.Flyout?.Hide();
        MicMenuButton.Flyout?.Hide();
        IsMenuOpen = false;
    }

    public void SetRecording()
    {
        CloseMenus();
        SystemButton.IsVisible = QualityCombo.IsVisible = FormatCombo.IsVisible = CancelButton.IsVisible = StartButton.IsVisible = false;
        ZoomButton.IsVisible = DrawButton.IsVisible = PauseButton.IsVisible = DiscardButton.IsVisible = StopButton.IsVisible = true;
        Pulse.Fill = Red;
    }

    /// <summary>Define o microfone e o volume escolhidos (das preferências).</summary>
    public void SetMic(string? device, int volume)
    {
        MicDevice = device;
        MicVolume = Math.Clamp(volume, 0, 200);
        _populating = true;
        MicVolumeSlider.Value = MicVolume;
        MicVolumeText.Text = MicVolume + "%";
        _populating = false;
    }

    public void SetMics(List<AudioDevices.Mic> mics)
    {
        _populating = true;
        _mics = mics;
        MicCombo.ItemsSource = mics.Select(m => m.Name).ToList();
        var index = mics.FindIndex(m => m.Id == MicDevice);
        MicCombo.SelectedIndex = index >= 0 ? index : 0;
        _populating = false;
    }

    public void SetCameras(List<CameraSource.Device> cameras, string? selectedId)
    {
        _populating = true;
        _cameras = cameras;
        CameraCombo.ItemsSource = cameras.Select(c => c.Name).ToList();
        var index = cameras.FindIndex(c => c.Id == selectedId);
        CameraCombo.SelectedIndex = index >= 0 ? index : (cameras.Count > 0 ? 0 : -1);
        _populating = false;
    }

    /// <summary>Os menus abrem para o lado oposto à área gravada (senão entrariam no vídeo).</summary>
    public void SetMenusBelow(bool below)
    {
        var placement = below ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.TopEdgeAlignedRight;
        foreach (var button in new[] { CameraMenuButton, MicMenuButton })
            if (button.Flyout is Avalonia.Controls.Primitives.PopupFlyoutBase flyout)
                flyout.Placement = placement;
    }

    /// <summary>Mostra o "✕" que recolhe o painel para a bolinha.</summary>
    public void SetCollapsible(bool on) => CollapseButton.IsVisible = on;

    public void SetCameraBorder(int thickness)
    {
        _populating = true;
        CameraBorderSlider.Value = thickness;
        CameraBorderText.Text = thickness == 0 ? "sem borda" : thickness + " px";
        _populating = false;
    }

    public void SetCameraShape(bool circle)
    {
        ShapeRectButton.Classes.Set("primary", !circle);
        ShapeCircleButton.Classes.Set("primary", circle);
    }

    /// <summary>Destaca o botão enquanto a câmera está sobre a tela.</summary>
    public void SetCamera(bool on) => CameraSplit.Classes.Set("on", on);

    public void SetZoom(bool on) => ZoomButton.Classes.Set("primary", on);

    public void SetDrawing(bool on) => DrawButton.Classes.Set("primary", on);

    /// <summary>Mostra a barra de ferramentas do desenho dentro do painel (null a esconde).</summary>
    public void ShowTools(Overlay.AnnotationToolbar? toolbar)
    {
        if (toolbar?.Content is Avalonia.Controls.Border border)
        {
            // Já está dentro do painel: sem fundo, borda e sombra próprios
            border.Background = Brushes.Transparent;
            border.BorderThickness = default;
            border.BoxShadow = default;
            border.Margin = default;
            border.Padding = default;
        }
        ToolbarHost.Content = toolbar;
        ToolbarHost.IsVisible = toolbar is not null;
    }

    public void SetTime(TimeSpan elapsed, bool paused, string? note, TimeSpan? limit = null)
    {
        StatusText.Text = (paused ? "Pausado  ·  " : "Gravando  ·  ") + FormatTime(elapsed)
            + (limit is { } max ? " / " + FormatTime(max) : "");
        DetailText.Text = note ?? DescribeAudio();
        PauseButton.Content = paused ? "Continuar" : "Pausar";
        Pulse.Fill = paused ? Yellow : Red;
        Pulse.Opacity = paused || (int)elapsed.TotalSeconds % 2 == 0 ? 1 : 0.35;
    }

    public void SetBusy(string status)
    {
        DisarmDiscard();
        ZoomButton.IsEnabled = DrawButton.IsEnabled = PauseButton.IsEnabled = DiscardButton.IsEnabled = StopButton.IsEnabled = false;
        StatusText.Text = status;
        DetailText.Text = "";
    }

    private string DescribeAudio() => Format == RecordFormat.Gif ? "GIF  ·  sem áudio" : (MicEnabled, SystemAudioEnabled) switch
    {
        (true, true) => "Microfone e áudio do PC",
        (true, false) => "Só microfone",
        (false, true) => "Só áudio do PC",
        _ => "Sem áudio",
    };

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (StartButton.IsVisible && e.Key == Key.Escape)
            CancelRequested?.Invoke(this, EventArgs.Empty);
        else if (StartButton.IsVisible && e.Key == Key.Enter)
            StartRequested?.Invoke(this, EventArgs.Empty);
    }
}
