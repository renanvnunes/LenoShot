using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LenoShot.Controls;
using LenoShot.Services;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;

namespace LenoShot.Settings;

public partial class SettingsWindow : ChromeWindow
{
    private static readonly string[] Palette = ["#FF453A", "#FFD60A", "#32D74B", "#0A84FF", "#FFFFFF", "#141416"];

    private static readonly (string Keys, string Action)[] CaptureKeys =
    [
        ("L", "Linha"), ("P", "Caneta"),
        ("A", "Seta"), ("R", "Retângulo"),
        ("C", "Círculo"), ("N", "Marcador numerado"),
        ("M", "Marca-texto"), ("T", "Texto"),
        ("B", "Pixelizar"), ("Ctrl + Z", "Desfazer"),
        ("Delete", "Apagar todos os desenhos"),
        ("Shift", "Quadrado / círculo perfeito / ângulo de 45°"),
        ("Enter", "Copiar"), ("Ctrl + S", "Salvar"),
        ("O", "Captura com rolagem"), ("V", "Gravar vídeo da área"),
        ("1 – 6", "Escolher a cor"), ("Esc", "Cancelar"),
    ];

    private static readonly int[] DelayOptions = [0, 3, 5, 10];
    private static readonly int[] FpsOptions = [15, 24, 30, 60];
    private static readonly int[] GifLimitOptions = [5, 10, 15, 30];

    private readonly AppSettings _settings = AppSettings.Current;
    private readonly Dictionary<SystemIntegration.ShortcutSlot, string?> _shortcuts = new();
    private SystemIntegration.ShortcutSlot? _recordingSlot;
    private bool _recording => _recordingSlot is not null;

    private Button ButtonFor(SystemIntegration.ShortcutSlot slot) =>
        slot == SystemIntegration.ShortcutSlot.Capture ? ShortcutButton : ZoomShortcutButton;

    private TextBlock HintFor(SystemIntegration.ShortcutSlot slot) =>
        slot == SystemIntegration.ShortcutSlot.Capture ? ShortcutHint : ZoomShortcutHint;

    private static string HintText(SystemIntegration.ShortcutSlot slot) =>
        slot == SystemIntegration.ShortcutSlot.Capture
            ? "Clique e pressione a nova combinação de teclas"
            : "Lupa no mouse com o fundo desfocado. Clique e pressione a combinação de teclas";

    public SettingsWindow()
    {
        InitializeComponent();

        Icon = AppIcon.Create();
        AppIconImage.Source = AppIcon.CreateBitmap();
        SubtitleText.Text = $"Configurações · versão {About.AboutWindow.AppVersion}";
        AboutButton.Click += (_, _) => (Avalonia.Application.Current as App)?.OpenAbout();

        // Pasta
        FolderText.Text = _settings.SaveFolder;
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();

        // Vídeo
        VideoFolderText.Text = _settings.VideoFolder;
        VideoFolderButton.Click += async (_, _) => await ChooseVideoFolderAsync();
        FpsCombo.SelectedIndex = Math.Max(0, Array.IndexOf(FpsOptions, _settings.RecordFps));
        FpsCombo.SelectionChanged += (_, _) =>
            Update(s => s.RecordFps = FpsOptions[Math.Max(0, FpsCombo.SelectedIndex)]);
        var gifIndex = Array.IndexOf(GifLimitOptions, _settings.GifMaxSeconds);
        GifLimitCombo.SelectedIndex = gifIndex >= 0 ? gifIndex : 1;
        GifLimitCombo.SelectionChanged += (_, _) =>
            Update(s => s.GifMaxSeconds = GifLimitOptions[Math.Max(0, GifLimitCombo.SelectedIndex)]);

        // Notificações
        NotifySaveToggle.IsChecked = _settings.NotifyOnSave;
        NotifySaveToggle.IsCheckedChanged += (_, _) => Update(s => s.NotifyOnSave = NotifySaveToggle.IsChecked == true);
        EditAfterToggle.IsChecked = _settings.EditAfterRecording;
        EditAfterToggle.IsCheckedChanged += (_, _) => Update(s => s.EditAfterRecording = EditAfterToggle.IsChecked == true);
        NotifyCopyToggle.IsChecked = _settings.NotifyOnCopy;
        NotifyCopyToggle.IsCheckedChanged += (_, _) => Update(s => s.NotifyOnCopy = NotifyCopyToggle.IsChecked == true);

        // Imagens: menu no botão direito do gerenciador de arquivos e qualidade da conversão
        FileManagerToggle.IsChecked = _settings.FileManagerIntegration;
        FileManagerToggle.IsCheckedChanged += (_, _) =>
        {
            var on = FileManagerToggle.IsChecked == true;
            Update(s => s.FileManagerIntegration = on);
            _ = Task.Run(() => FileManagerIntegration.Apply(on));
            if (on && !OperatingSystem.IsWindows())
                FileManagerHint.Text = "Pronto. Se o item não aparecer, feche e abra o gerenciador de arquivos";
        };
        if (OperatingSystem.IsWindows())
            FileManagerHint.Text = "Editar, converter e copiar como Base64. No Windows 11, fica em \"Mostrar mais opções\"";
        int[] qualities = [100, 90, 75, 55];
        ImageQualityCombo.SelectedIndex = Math.Max(0, Array.FindIndex(qualities, q => q <= _settings.ImageQuality));
        ImageQualityCombo.SelectionChanged += (_, _) =>
            Update(s => s.ImageQuality = qualities[Math.Clamp(ImageQualityCombo.SelectedIndex, 0, qualities.Length - 1)]);

        // Atraso do atalho
        DelayCombo.SelectedIndex = Math.Max(0, Array.IndexOf(DelayOptions, _settings.ShortcutDelaySeconds));
        DelayCombo.SelectionChanged += (_, _) =>
            Update(s => s.ShortcutDelaySeconds = DelayOptions[Math.Max(0, DelayCombo.SelectedIndex)]);

        // Início automático
        AutostartToggle.IsChecked = SystemIntegration.IsAutostartEnabled;
        AutostartToggle.IsCheckedChanged += (_, _) => SystemIntegration.SetAutostart(AutostartToggle.IsChecked == true);
        SetupUpdates();

        // Espessura
        ThicknessSlider.Value = _settings.DefaultThickness;
        ThicknessText.Text = $"{_settings.DefaultThickness:0}";
        ThicknessSlider.ValueChanged += (_, e) =>
        {
            ThicknessText.Text = $"{e.NewValue:0}";
            Update(s => s.DefaultThickness = e.NewValue);
        };

        BuildColorSwatches();
        BuildAccentSwatches();
        AccentTheme.Changed += OnAccentChanged;
        Closed += (_, _) => AccentTheme.Changed -= OnAccentChanged;
        BuildKeysGrid();

        // Atalhos globais (captura e zoom)
        foreach (var slot in new[] { SystemIntegration.ShortcutSlot.Capture, SystemIntegration.ShortcutSlot.Zoom })
        {
            var current = slot;
            ButtonFor(current).Click += async (_, _) =>
            {
                if (_recordingSlot == current)
                    await StopRecordingAsync(null);
                else
                {
                    if (_recording)
                        await StopRecordingAsync(null);
                    await StartRecordingAsync(current);
                }
            };
        }
        Opened += async (_, _) =>
        {
            foreach (var slot in new[] { SystemIntegration.ShortcutSlot.Capture, SystemIntegration.ShortcutSlot.Zoom })
            {
                _shortcuts[slot] = await SystemIntegration.GetShortcutAsync(slot);
                ButtonFor(slot).Content = ShortcutFormat.ToDisplay(_shortcuts[slot]);
            }
        };
        Closing += async (_, _) =>
        {
            if (_recording)
                await StopRecordingAsync(null);
        };
    }

    private void Update(Action<AppSettings> change)
    {
        change(_settings);
        _settings.Save();
    }

    // ───────────── Pasta de destino ─────────────

    private async Task ChooseFolderAsync()
    {
        var start = await StorageProvider.TryGetFolderFromPathAsync(_settings.SaveFolder);
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Escolha onde salvar as capturas",
            SuggestedStartLocation = start,
        });

        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            Update(s => s.SaveFolder = path);
            FolderText.Text = path;
        }
    }

    private async Task ChooseVideoFolderAsync()
    {
        var start = await StorageProvider.TryGetFolderFromPathAsync(_settings.VideoFolder);
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Escolha onde salvar as gravações",
            SuggestedStartLocation = start,
        });

        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            Update(s => s.VideoFolder = path);
            VideoFolderText.Text = path;
        }
    }

    // ───────────── Cor padrão ─────────────

    private void BuildColorSwatches()
    {
        foreach (var hex in Palette)
        {
            var button = new Button
            {
                Classes = { "swatch" },
                Content = new Border { Classes = { "ring" }, Child = new Ellipse { Fill = SolidColorBrush.Parse(hex) } },
            };
            button.Classes.Set("selected", string.Equals(hex, _settings.DefaultColor, StringComparison.OrdinalIgnoreCase));
            button.Click += (_, _) =>
            {
                Update(s => s.DefaultColor = hex);
                foreach (var b in ColorSwatches.Children.OfType<Button>())
                    b.Classes.Set("selected", b == button);
            };
            ColorSwatches.Children.Add(button);
        }
    }

    // ───────────── Cor do app ─────────────

    private void BuildAccentSwatches()
    {
        var current = AccentTheme.ToHex(AccentTheme.Color);
        foreach (var (name, hex) in AccentTheme.Presets)
        {
            var button = new Button
            {
                Classes = { "swatch" },
                Content = new Border { Classes = { "ring" }, Child = new Ellipse { Fill = SolidColorBrush.Parse(hex) } },
            };
            ToolTip.SetTip(button, name);
            button.Classes.Set("selected", string.Equals(hex, current, StringComparison.OrdinalIgnoreCase));
            button.Click += (_, _) =>
            {
                foreach (var b in AccentSwatches.Children.OfType<Button>())
                    b.Classes.Set("selected", b == button);
                AccentTheme.Set(AccentTheme.Parse(hex));
            };
            AccentSwatches.Children.Add(button);
        }
    }

    private void OnAccentChanged(object? sender, EventArgs e)
    {
        AppIconImage.Source = AppIcon.CreateBitmap();
        AccentHint.Text = SystemIntegration.IsSystemInstall
            ? "Muda botões, destaques e o ícone. O ícone do menu de aplicativos pode levar um tempo (ou um novo login) para mudar"
            : "Muda botões, destaques e o ícone";
    }

    // ───────────── Atalhos da captura (referência) ─────────────

    private void BuildKeysGrid()
    {
        for (var i = 0; i < CaptureKeys.Length; i++)
        {
            var (keys, action) = CaptureKeys[i];
            var row = i / 2;
            var col = i % 2 * 2;

            var cap = new Border
            {
                Background = SolidColorBrush.Parse("#26262A"),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2),
                Margin = new Thickness(0, 4, 10, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = keys, FontSize = 11.5, FontWeight = FontWeight.Light, Foreground = SolidColorBrush.Parse("#F5F5F7") },
            };
            var label = new TextBlock
            {
                Text = action, FontSize = 12.5, Foreground = SolidColorBrush.Parse("#C7C7CC"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
            };

            Grid.SetRow(cap, row); Grid.SetColumn(cap, col);
            Grid.SetRow(label, row); Grid.SetColumn(label, col + 1);
            KeysGrid.Children.Add(cap);
            KeysGrid.Children.Add(label);
        }
    }

    // ───────────── Atualizações ─────────────

    private void SetupUpdates()
    {
        AutoUpdateHint.Text = OperatingSystem.IsWindows()
            ? "Busca uma vez por dia ao iniciar e instala sozinho. Contacta o GitHub."
            : "Busca uma vez por dia ao iniciar e avisa; a instalação pede a senha. Contacta o GitHub.";
        AutoUpdateToggle.IsChecked = AppSettings.Current.AutoUpdate;
        AutoUpdateToggle.IsCheckedChanged += (_, _) =>
        {
            AppSettings.Current.AutoUpdate = AutoUpdateToggle.IsChecked == true;
            AppSettings.Current.Save();
        };

        UpdateDetail.Text = $"Versão instalada: {UpdateService.CurrentVersion}";
        ShowUpdate(UpdateService.Available);
        UpdateButton.Click += async (_, _) =>
        {
            UpdateButton.IsEnabled = false;
            try
            {
                if (_pendingUpdate is { } update)
                {
                    UpdateStatus.Text = "Baixando e instalando…";
                    if (await UpdateService.InstallAsync(update) is { } error)
                    {
                        UpdateStatus.Text = "Não foi possível atualizar";
                        UpdateDetail.Text = error;
                    }
                    return;
                }

                UpdateStatus.Text = "Buscando…";
                var result = await UpdateService.CheckAsync();
                if (result.Error is not null)
                {
                    UpdateStatus.Text = "Não foi possível buscar";
                    UpdateDetail.Text = result.Error;
                }
                else if (result.Update is null)
                {
                    UpdateStatus.Text = "Você está na versão mais recente";
                    UpdateDetail.Text = $"Versão instalada: {UpdateService.CurrentVersion}";
                }
                else
                    ShowUpdate(result.Update);
            }
            finally
            {
                UpdateButton.IsEnabled = true;
            }
        };
    }

    private UpdateInfo? _pendingUpdate;

    private void ShowUpdate(UpdateInfo? update)
    {
        _pendingUpdate = update;
        if (update is null)
            return;
        UpdateStatus.Text = $"Nova versão {update.Version} disponível";
        UpdateDetail.Text = $"Instalada: {UpdateService.CurrentVersion}";
        UpdateButton.Content = "Instalar";
    }

    // ───────────── Gravação do atalho global ─────────────

    private async Task StartRecordingAsync(SystemIntegration.ShortcutSlot slot)
    {
        _recordingSlot = slot;
        ButtonFor(slot).Classes.Add("recording");
        ButtonFor(slot).Content = "Pressione…";
        HintFor(slot).Text = $"Esc cancela. Use Ctrl/Alt/{ShortcutFormat.SuperName} + tecla, F1–F24 ou Print.";

        // Desliga o atalho atual enquanto grava, senão o sistema o intercepta e dispara a ação
        await SystemIntegration.SetShortcutAsync("", slot);

        // No Windows a tecla Print Screen não chega à janela: o app a recebe à parte
        SystemIntegration.ListenPrintScreen(async accelerator =>
        {
            if (_recordingSlot == slot)
                await StopRecordingAsync(accelerator);
        });
    }

    private async Task StopRecordingAsync(string? newShortcut)
    {
        if (_recordingSlot is not { } slot)
            return;
        _recordingSlot = null;
        ButtonFor(slot).Classes.Remove("recording");
        SystemIntegration.ListenPrintScreen(null);

        string? hint = null;
        if (newShortcut is not null)
        {
            if (await SystemIntegration.SetShortcutAsync(newShortcut, slot))
            {
                _shortcuts[slot] = newShortcut;
                SystemIntegration.SaveShortcut(newShortcut, slot);
            }
            else
            {
                // Recusado (outro programa já usa a combinação): volta ao atalho anterior
                hint = $"{ShortcutFormat.ToDisplay(newShortcut)} já está em uso por outro programa. Tente outra combinação.";
                newShortcut = null;
            }
        }

        if (newShortcut is null)
            await SystemIntegration.SetShortcutAsync(_shortcuts.GetValueOrDefault(slot) ?? "", slot);
        ButtonFor(slot).Content = ShortcutFormat.ToDisplay(_shortcuts.GetValueOrDefault(slot));
        HintFor(slot).Text = hint ?? HintText(slot);
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        if (!_recording)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            await StopRecordingAsync(null);
            return;
        }

        // Teclas modificadoras sozinhas ainda não formam um atalho
        if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return;

        var accelerator = ShortcutFormat.ToAccelerator(e.Key, e.KeyModifiers);
        if (accelerator is null)
        {
            HintFor(_recordingSlot!.Value).Text = $"Essa combinação não pode ser usada. Tente com Ctrl, Alt ou {ShortcutFormat.SuperName}.";
            return;
        }

        await StopRecordingAsync(accelerator);
    }
}
