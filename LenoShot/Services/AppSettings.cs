using System.Text.Json;
using System.Text.Json.Serialization;

namespace LenoShot.Services;

/// <summary>
/// Preferências do usuário, guardadas em ~/.config/LenoShot/settings.json
/// (no Windows, %APPDATA%\LenoShot\settings.json).
/// </summary>
public sealed class AppSettings
{
    public string SaveFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "LenoShot");

    // ───────────── Gravação de tela ─────────────

    public string VideoFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LenoShot");
    public int RecordFps { get; set; } = 30;

    /// <summary>Altura máxima do vídeo em pixels (1080, 720, 480); 0 = tamanho original da área.</summary>
    public int RecordMaxHeight { get; set; }
    public bool RecordMic { get; set; }
    public bool RecordSystemAudio { get; set; } = true;

    /// <summary>Formato do arquivo: "mp4", "webm" ou "gif".</summary>
    public string RecordFormat { get; set; } = "mp4";

    // ───────────── Câmera na gravação ─────────────

    /// <summary>Mostra a câmera sobre a tela durante a gravação.</summary>
    public bool RecordCamera { get; set; }

    /// <summary>Largura da câmera na tela, em pixels (a roda do mouse sobre ela ajusta).</summary>
    public int CameraWidth { get; set; } = 280;

    /// <summary>Câmera escolhida (id do dispositivo); vazio = a primeira.</summary>
    public string? CameraDevice { get; set; }

    /// <summary>Microfone escolhido (nome da fonte); vazio = o padrão do sistema.</summary>
    public string? MicDevice { get; set; }

    /// <summary>Volume do microfone na gravação, em porcentagem.</summary>
    public int MicVolume { get; set; } = 100;

    /// <summary>Espessura da borda da câmera (0 = sem borda).</summary>
    public int CameraBorder { get; set; } = 3;

    /// <summary>Câmera em círculo (senão, retângulo de cantos arredondados).</summary>
    public bool CameraCircle { get; set; }

    /// <summary>Abre o editor de vídeo (cortar, desenhar, desfocar) quando a gravação termina.</summary>
    public bool EditAfterRecording { get; set; } = true;

    /// <summary>Duração máxima de um GIF, em segundos (a gravação para sozinha ao chegar nela).</summary>
    public int GifMaxSeconds { get; set; } = 10;

    /// <summary>Cor de destaque do app (botões, seleção, ícone).</summary>
    public string AccentColor { get; set; } = AccentTheme.DefaultHex;

    public string DefaultColor { get; set; } = "#FF453A";
    public double DefaultThickness { get; set; } = 4;
    public bool NotifyOnSave { get; set; } = true;
    public bool NotifyOnCopy { get; set; } = true;

    /// <summary>Segundos de espera quando a captura é aberta pelo atalho (0 = imediata).</summary>
    public int ShortcutDelaySeconds { get; set; }

    // ───────────── Atalhos globais (só Windows; no Linux ficam nos atalhos do GNOME) ─────────────

    /// <summary>Atalho da captura no formato do GNOME (ex.: "Print", "&lt;Control&gt;&lt;Shift&gt;s"); vazio = nenhum.</summary>
    public string? CaptureShortcut { get; set; } = "Print";
    /// <summary>Atalho do zoom na gravação; vazio = nenhum.</summary>
    public string? ZoomShortcut { get; set; }

    /// <summary>Linux: o atalho padrão (Print) já foi aplicado uma vez; depois disso vale a escolha do usuário.</summary>
    public bool LinuxShortcutInitialized { get; set; }

    // ───────────── Atualizações ─────────────

    /// <summary>Busca nova versão ao iniciar (no máximo 1 vez por dia) e, no Windows, instala sozinha.</summary>
    public bool AutoUpdate { get; set; }
    public DateTime LastUpdateCheck { get; set; }

    // ───────────── Imagens ─────────────

    /// <summary>Qualidade (0–100) ao converter para JPG, WebP e AVIF.</summary>
    public int ImageQuality { get; set; } = 90;

    /// <summary>Itens do LenoShot no menu do botão direito do gerenciador de arquivos (editar, converter, Base64).</summary>
    public bool FileManagerIntegration { get; set; } = true;

    /// <summary>Arredondamento dos cantos (px) e intensidade (0–100) da sombra; lembram o último ajuste (a sombra em si começa sempre desligada).</summary>
    public int ShadowRadius { get; set; } = 10;
    public int ShadowIntensity { get; set; } = 60;

    /// <summary>Formato da cor copiada pelo conta-gotas: 0 = HEX, 1 = RGB, 2 = HSL.</summary>
    public int ColorFormat { get; set; }

    // ───────────── Persistência ─────────────

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LenoShot", "settings.json");

    private static AppSettings? s_current;

    public static AppSettings Current => s_current ??= Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJsonContext.Default.AppSettings)
                       ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoShot] configurações inválidas, usando padrões: {ex.Message}");
        }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SettingsJsonContext.Default.AppSettings));
    }
}

// Geração de código do System.Text.Json: necessária para funcionar com Native AOT (sem reflexão).
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
