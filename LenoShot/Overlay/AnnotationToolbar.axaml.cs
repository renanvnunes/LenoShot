using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using LenoShot.Services;

namespace LenoShot.Overlay;

/// <summary>
/// Barra de ferramentas de anotação, usada na captura e no editor da captura com rolagem.
/// Controla ferramenta, cor e desfazer de um <see cref="SelectionCanvas"/> e trata os atalhos de teclado.
/// </summary>
public partial class AnnotationToolbar : UserControl
{
    private static readonly Color[] Palette =
    [
        Color.Parse("#FF453A"), // vermelho
        Color.Parse("#FFD60A"), // amarelo
        Color.Parse("#32D74B"), // verde
        Color.Parse("#0A84FF"), // azul
        Color.Parse("#FFFFFF"), // branco
        Color.Parse("#141416"), // preto
    ];

    private readonly Dictionary<Tool, Button> _toolButtons;
    private SelectionCanvas? _canvas;

    public event EventHandler? SaveRequested;
    /// <summary>"Salvar como cópia…" / "Salvar como…" (só quando o menu de salvar está ligado).</summary>
    public event EventHandler? SaveAsRequested;
    public event EventHandler? CopyRequested;
    public event EventHandler? CloseRequested;
    public event EventHandler? ScrollCaptureRequested;
    public event EventHandler? RecordRequested;
    public event EventHandler? OcrRequested;
    public event EventHandler? PinRequested;

    public AnnotationToolbar()
    {
        InitializeComponent();

        _toolButtons = new()
        {
            [Tool.Line] = LineButton,
            [Tool.Pen] = PenButton,
            [Tool.Arrow] = ArrowButton,
            [Tool.Rectangle] = RectangleButton,
            [Tool.Ellipse] = EllipseButton,
            [Tool.Counter] = CounterButton,
            [Tool.Marker] = MarkerButton,
            [Tool.Text] = TextButton,
            [Tool.Pixelate] = PixelateButton,
            [Tool.Blur] = BlurButton,
            [Tool.Crop] = CropButton,
        };
        foreach (var (tool, button) in _toolButtons)
            button.Click += (_, _) => SelectTool(tool);

        UndoButton.Click += (_, _) => _canvas?.Undo();
        SaveButton.Click += (_, _) =>
        {
            if (!_saveMenu)
                SaveRequested?.Invoke(this, EventArgs.Empty);
        };
        CopyButton.Click += (_, _) => CopyRequested?.Invoke(this, EventArgs.Empty);
        CloseButton.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        ScrollButton.Click += (_, _) => ScrollCaptureRequested?.Invoke(this, EventArgs.Empty);
        RecordButton.Click += (_, _) => RecordRequested?.Invoke(this, EventArgs.Empty);
        OcrButton.Click += (_, _) => OcrRequested?.Invoke(this, EventArgs.Empty);
        PinButton.Click += (_, _) => PinRequested?.Invoke(this, EventArgs.Empty);
        ClearButton.Click += (_, _) => _canvas?.ClearAnnotations();
        SetupShadow();
    }

    /// <summary>Quem fornece a imagem da seleção atual, para a pré-visualização da sombra.</summary>
    public Func<Avalonia.Media.Imaging.Bitmap?>? PreviewSource { get; set; }

    private bool _shadowOn;
    private int _shadowRadius;
    private int _shadowIntensity;

    /// <summary>Sombra escolhida para esta captura (null = sem sombra).</summary>
    public ShadowOptions? Shadow => _shadowOn ? new ShadowOptions(_shadowRadius, _shadowIntensity) : null;

    /// <summary>A sombra começa desligada em toda captura; o arredondamento e a intensidade lembram o último ajuste.</summary>
    private void SetupShadow()
    {
        var settings = AppSettings.Current;
        _shadowOn = false; // sempre começa desligado; só o arredondamento e a intensidade são lembrados
        _shadowRadius = settings.ShadowRadius;
        _shadowIntensity = settings.ShadowIntensity;
        ShadowButton.Classes.Set("selected", _shadowOn);

        var toggle = new ToggleSwitch { IsChecked = _shadowOn, OnContent = null, OffContent = null };
        var radius = new Slider { Minimum = 0, Maximum = 30, Value = _shadowRadius, Width = 180, TickFrequency = 1, IsSnapToTickEnabled = true };
        var intensity = new Slider { Minimum = 0, Maximum = 100, Value = _shadowIntensity, Width = 180, TickFrequency = 5, IsSnapToTickEnabled = true };

        void Changed()
        {
            _shadowOn = toggle.IsChecked == true;
            _shadowRadius = (int)Math.Round(radius.Value);
            _shadowIntensity = (int)Math.Round(intensity.Value);
            ShadowButton.Classes.Set("selected", _shadowOn);
            var s = AppSettings.Current;
            s.ShadowRadius = _shadowRadius;
            s.ShadowIntensity = _shadowIntensity;
            s.Save();
        }

        // Pré-visualização: miniatura da seleção com a moldura, refeita (com pequena espera) a cada ajuste
        var preview = new Image { Stretch = Stretch.None, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        Avalonia.Media.Imaging.Bitmap? shown = null;
        void Refresh()
        {
            timer.Stop();
            using var source = PreviewSource?.Invoke();
            if (source is null)
                return;
            var scale = Math.Min(1.0, Math.Min(260.0 / source.PixelSize.Width, 150.0 / source.PixelSize.Height));
            var options = _shadowOn ? new ShadowOptions(_shadowRadius, _shadowIntensity) : new ShadowOptions(0, 0);
            var next = ShadowFrame.Apply(source, options, scale);
            preview.Source = next;
            shown?.Dispose();
            shown = next;
        }
        timer.Tick += (_, _) => Refresh();

        toggle.IsCheckedChanged += (_, _) => { Changed(); timer.Stop(); timer.Start(); };
        radius.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { Changed(); timer.Stop(); timer.Start(); } };
        intensity.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { Changed(); timer.Stop(); timer.Start(); } };

        static TextBlock Label(string text) => new() { Text = text, FontSize = 12, Foreground = Brushes.Gray };
        var flyout = new Flyout
        {
            Placement = Avalonia.Controls.PlacementMode.Top,
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#F2F2F5")), CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(4), MinHeight = 100, Child = preview,
                    },
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Sombra", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, toggle } },
                    Label("Cantos arredondados"), radius,
                    Label("Intensidade da sombra"), intensity,
                },
            },
        };
        flyout.Opened += (_, _) => Refresh();
        flyout.Closed += (_, _) =>
        {
            timer.Stop();
            preview.Source = null;
            shown?.Dispose();
            shown = null;
        };
        ShadowButton.Flyout = flyout;
    }

    /// <summary>
    /// Barra do desenho ao vivo (durante a gravação): sem salvar/copiar/pixelizar, com "apagar tudo",
    /// e o botão de fechar sai do modo desenho.
    /// </summary>
    public void UseLiveMode()
    {
        ShowScrollButton = false;
        SaveButton.IsVisible = CopyButton.IsVisible = false;
        ClearButton.IsVisible = true;
        ThicknessDivider.IsVisible = ThicknessSlider.IsVisible = true;
        ToolTip.SetTip(CloseButton, "Sair do modo desenho  (Esc)");
    }

    /// <summary>Mostra a ferramenta de recorte (editor de imagem).</summary>
    public bool ShowCropButton
    {
        get => CropButton.IsVisible;
        set => CropButton.IsVisible = CropDivider.IsVisible = value;
    }

    private bool _saveMenu;

    /// <summary>
    /// Troca o "Salvar" por um menu com duas opções (editor): salvar direto e salvar como.
    /// Ctrl+S faz a primeira e Ctrl+Shift+S a segunda.
    /// </summary>
    public void UseSaveMenu(string saveLabel, string saveAsLabel)
    {
        _saveMenu = true;
        var save = new MenuItem { Header = saveLabel, InputGesture = new KeyGesture(Key.S, KeyModifiers.Control) };
        var saveAs = new MenuItem { Header = saveAsLabel, InputGesture = new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift) };
        save.Click += (_, _) => SaveRequested?.Invoke(this, EventArgs.Empty);
        saveAs.Click += (_, _) => SaveAsRequested?.Invoke(this, EventArgs.Empty);
        SaveButton.Flyout = new MenuFlyout { Placement = Avalonia.Controls.PlacementMode.BottomEdgeAlignedRight, Items = { save, saveAs } };
        ToolTip.SetTip(SaveButton, "Salvar  (Ctrl+S · Ctrl+Shift+S salva como)");
    }

    /// <summary>Mostra os botões de captura com rolagem e de gravação (só fazem sentido na sobreposição).</summary>
    public bool ShowScrollButton
    {
        get => ScrollButton.IsVisible;
        set => ScrollButton.IsVisible = RecordButton.IsVisible = OcrButton.IsVisible = PinButton.IsVisible = ShadowButton.IsVisible = value;
    }

    /// <summary>Liga a barra a uma área de desenho e aplica as preferências do usuário.</summary>
    public void Attach(SelectionCanvas canvas)
    {
        _canvas = canvas;

        var settings = AppSettings.Current;
        if (Color.TryParse(settings.DefaultColor, out var defaultColor))
            canvas.CurrentColor = defaultColor;
        canvas.CurrentSize = settings.DefaultThickness;
        canvas.AnnotationsChanged += (_, _) => UndoButton.IsEnabled = canvas.CanUndo;

        // Espessura: o controle e a roda do mouse mantêm o mesmo valor
        ThicknessSlider.Value = canvas.CurrentSize;
        ThicknessSlider.ValueChanged += (_, e) => canvas.CurrentSize = e.NewValue;
        canvas.ThicknessChanged += (_, _) => ThicknessSlider.Value = canvas.CurrentSize;
        ThicknessSlider.Focusable = false;

        BuildSwatches();

        // Botões não recebem foco: Enter/Espaço devem ir para o app, não "clicar" no último botão.
        foreach (var button in this.GetLogicalDescendants().OfType<Button>())
            button.Focusable = false;
    }

    public void ResetUndo() => UndoButton.IsEnabled = false;

    private void BuildSwatches()
    {
        Swatches.Children.Clear();
        foreach (var color in Palette)
        {
            var button = new Button
            {
                Classes = { "swatch" },
                Focusable = false,
                Content = new Border { Classes = { "ring" }, Child = new Ellipse { Fill = new SolidColorBrush(color) } },
            };
            button.Classes.Set("selected", color == _canvas!.CurrentColor);
            button.Click += (_, _) => SelectColor(color);
            Swatches.Children.Add(button);
        }
    }

    private void SelectColor(Color color)
    {
        if (_canvas is null)
            return;

        _canvas.CurrentColor = color;
        for (var i = 0; i < Swatches.Children.Count; i++)
            if (Swatches.Children[i] is Button b)
                b.Classes.Set("selected", Palette[i] == color);

        // Escolher uma cor sem ferramenta ativa já liga a caneta
        if (_canvas.CurrentTool == Tool.None)
            SelectTool(Tool.Pen);
    }

    public void SelectTool(Tool tool)
    {
        if (_canvas is null)
            return;

        _canvas.CommitText();

        // Clicar de novo na ferramenta ativa volta para o modo de seleção
        _canvas.CurrentTool = _canvas.CurrentTool == tool ? Tool.None : tool;

        foreach (var (t, button) in _toolButtons)
            button.Classes.Set("selected", t == _canvas.CurrentTool);

        // Fora do recorte, as anotações continuam ali; o recorte fica escurecido em volta
        _canvas.InvalidateVisual();

        _canvas.Cursor = new Cursor(_canvas.CurrentTool switch
        {
            Tool.Text => StandardCursorType.Ibeam,
            Tool.None when _canvas.EditorMode => StandardCursorType.Arrow,
            _ => StandardCursorType.Cross,
        });
    }

    // ───────────── Teclado ─────────────

    public bool HandleTextInput(TextInputEventArgs e)
    {
        if (_canvas is not { IsEditingText: true } || string.IsNullOrEmpty(e.Text))
            return false;
        _canvas.TypeText(e.Text);
        return true;
    }

    /// <summary>Trata os atalhos de teclado. Devolve true se a tecla foi usada.</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        if (_canvas is null)
            return false;

        // Enquanto digita, as teclas pertencem ao texto. Só as teclas de controle são
        // marcadas como tratadas: se marcar todas, o Avalonia não gera o TextInput (letras/acentos).
        if (_canvas.IsEditingText)
        {
            switch (e.Key)
            {
                case Key.Escape: _canvas.CancelText(); return true;
                case Key.Enter: _canvas.CommitText(); return true;
                case Key.Back: _canvas.Backspace(); return true;
                default: return false;
            }
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        // Recortando: Enter aplica (sai da ferramenta), Esc volta para a imagem inteira
        if (_canvas.IsCropping)
        {
            if (e.Key == Key.Enter)
            {
                SelectTool(Tool.None);
                return true;
            }
            if (e.Key == Key.Escape)
            {
                _canvas.ResetCrop();
                SelectTool(Tool.None);
                return true;
            }
        }

        switch (e.Key)
        {
            case Key.S when ctrl && _saveMenu && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                SaveAsRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.K when !ctrl && ShowCropButton: SelectTool(Tool.Crop); return true;
            case Key.Escape: CloseRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.Enter:
            case Key.C when ctrl: CopyRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.S when ctrl: SaveRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.Z when ctrl: _canvas.Undo(); return true;
            case Key.O when !ctrl && ShowScrollButton: ScrollCaptureRequested?.Invoke(this, EventArgs.Empty); return true;
            case >= Key.D1 and <= Key.D6 when !ctrl: SelectColor(Palette[e.Key - Key.D1]); return true;
            case Key.Delete: _canvas.ClearAnnotations(); return true;
            case Key.X when !ctrl && ShowScrollButton: OcrRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.F when !ctrl && ShowScrollButton: PinRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.V when !ctrl && ShowScrollButton: RecordRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.P when !ctrl: SelectTool(Tool.Pen); return true;
            case Key.L when !ctrl: SelectTool(Tool.Line); return true;
            case Key.A when !ctrl: SelectTool(Tool.Arrow); return true;
            case Key.R when !ctrl: SelectTool(Tool.Rectangle); return true;
            case Key.C when !ctrl: SelectTool(Tool.Ellipse); return true;
            case Key.N when !ctrl: SelectTool(Tool.Counter); return true;
            case Key.M when !ctrl: SelectTool(Tool.Marker); return true;
            case Key.T when !ctrl: SelectTool(Tool.Text); return true;
            case Key.B when !ctrl: SelectTool(Tool.Pixelate); return true;
            case Key.D when !ctrl: SelectTool(Tool.Blur); return true;
            default: return false;
        }
    }
}
