using System.Diagnostics;
using System.Text;
using Avalonia;
using LenoShot.Services;

namespace LenoShot.Recording;

/// <summary>Formato do arquivo final da gravação.</summary>
public enum RecordFormat
{
    Mp4,
    WebM,
    Gif,
}

/// <summary>
/// Grava uma área da tela com o ffmpeg (x11grab no Linux, gdigrab no Windows), com microfone
/// e/ou áudio do computador (PulseAudio no Linux, DirectShow no Windows).
/// A pausa funciona gravando em segmentos: pausar encerra o segmento atual, continuar abre
/// outro, e ao parar tudo é emendado num único arquivo. MP4 é emendado sem recodificar;
/// WebM (VP9/Opus) e GIF são convertidos a partir dos segmentos no final.
/// </summary>
public sealed class ScreenRecorder
{
    private readonly PixelRect _area;
    private readonly int _fps;
    private bool _mic;
    private bool _system;
    private string? _micDevice;
    private int _micVolume = 100;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"LenoShot-rec-{Guid.NewGuid():N}");
    private readonly List<string> _segments = [];
    private readonly Stopwatch _clock = new();
    private readonly StringBuilder _log = new();

    // ffmpeg em andamento: se o app for encerrado (Sair, SIGTERM) no meio da gravação,
    // o ffmpeg não pode ficar órfão capturando a tela e o microfone.
    private static readonly HashSet<Process> s_running = [];

    static ScreenRecorder() => AppDomain.CurrentDomain.ProcessExit += (_, _) => KillAll();

    private static void KillAll()
    {
        lock (s_running)
        {
            foreach (var p in s_running)
            {
                try { if (!p.HasExited) p.Kill(); } catch { /* já encerrou */ }
            }
        }
    }

    private Process? _process;
    private string? _micSource;
    private string? _systemSource;
    private bool _micActive;

    private readonly int _maxHeight;

    /// <summary>GIF: quadros por segundo e altura máxima, para o arquivo não ficar pesado.</summary>
    public const int GifFps = 12;
    public const int GifMaxHeight = 480;

    public ScreenRecorder(PixelRect area, int fps, bool mic, bool systemAudio, int maxHeight = 0,
        RecordFormat format = RecordFormat.Mp4, TimeSpan? maxDuration = null)
    {
        Format = format;
        MaxDuration = maxDuration;
        // GIF não tem som
        if (format == RecordFormat.Gif)
            mic = systemAudio = false;
        _maxHeight = maxHeight;
        // yuv420p exige largura e altura pares
        _area = new PixelRect(area.X, area.Y, Math.Max(2, area.Width & ~1), Math.Max(2, area.Height & ~1));
        _fps = Math.Clamp(fps, 5, 60);
        _mic = mic;
        _system = systemAudio;
    }

    public RecordFormat Format { get; }

    /// <summary>Duração máxima (usada no GIF); null = sem limite.</summary>
    public TimeSpan? MaxDuration { get; }

    public bool IsPaused { get; private set; }
    public bool IsRunning => _process is { HasExited: false };
    public TimeSpan Elapsed => _clock.Elapsed;

    /// <summary>Aviso não fatal (ex.: uma fonte de áudio não encontrada).</summary>
    public string? Warning { get; private set; }

    /// <summary>Últimas linhas de erro do ffmpeg, para mostrar ao usuário.</summary>
    public string LastLog => _log.ToString().Trim();

    public static bool IsFfmpegAvailable() => FindFfmpeg() is not null;

    // Fila maior nas entradas (evita "thread message queue blocking" com áudio). O ffmpeg 9 tirou
    // essa opção das entradas e recusa o comando inteiro, então só é usada nas versões anteriores.
    private static string[]? s_inputQueue;
    private static string[] InputQueue => s_inputQueue ?? [];

    private static async Task<string[]> DetectInputQueueAsync()
    {
        string[] queue = ["-thread_queue_size", "1024"];
        try
        {
            var psi = new ProcessStartInfo(FindFfmpeg() ?? "ffmpeg")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var arg in new[] { "-hide_banner", "-version" })
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process is null)
                return queue;
            var stderr = process.StandardError.ReadToEndAsync();
            var output = await process.StandardOutput.ReadToEndAsync();
            await stderr;
            await process.WaitForExitAsync();

            // "ffmpeg version 9.1-full_build…", "ffmpeg version n8.0…"; versões de git ("N-…") são recentes
            var match = System.Text.RegularExpressions.Regex.Match(output, @"ffmpeg version n?(\d+)\.");
            return match.Success && int.Parse(match.Groups[1].Value) < 9 ? queue : [];
        }
        catch (Exception)
        {
            return queue; // não deu para descobrir: mantém o comportamento de antes
        }
    }

    /// <summary>
    /// Caminho do ffmpeg: ao lado do app (no Windows dá para colocar o ffmpeg.exe junto) ou no PATH.
    /// No Windows também lê o PATH atual do registro, para achar um ffmpeg instalado (ex.: pelo
    /// winget) depois que o app já estava aberto.
    /// </summary>
    internal static string? FindFfmpeg()
    {
        var exe = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var dirs = new List<string> { AppContext.BaseDirectory };
        dirs.AddRange(SplitPath(Environment.GetEnvironmentVariable("PATH")));
        if (OperatingSystem.IsWindows())
        {
            dirs.AddRange(SplitPath(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)));
            dirs.AddRange(SplitPath(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine)));
        }

        foreach (var dir in dirs)
        {
            try
            {
                var candidate = Path.Combine(Environment.ExpandEnvironmentVariables(dir), exe);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // entrada inválida no PATH
            }
        }
        return null;
    }

    private static IEnumerable<string> SplitPath(string? path) =>
        (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(dir => dir.Trim('"'));

    // ───────────── Controle ─────────────

    /// <summary>Começa a gravar. Devolve false (com <see cref="LastLog"/>) se o ffmpeg não subiu.</summary>
    public async Task<bool> StartAsync()
    {
        Directory.CreateDirectory(_tempDir);
        s_inputQueue ??= await DetectInputQueueAsync();
        await ResolveAudioSourcesAsync();

        if (!await StartSegmentAsync())
        {
            Cleanup();
            return false;
        }

        _clock.Start();
        return true;
    }

    /// <summary>Microfone escolhido (null = padrão do sistema), volume em % e se está ligado.</summary>
    public void ConfigureMic(bool enabled, string? device, int volume)
    {
        if (Format == RecordFormat.Gif)
            return;
        _mic = enabled;
        _micDevice = device;
        _micVolume = Math.Clamp(volume, 0, 200);
    }

    /// <summary>
    /// Aplica a mudança de microfone à gravação em andamento: fecha o segmento e abre outro (uma
    /// pequena lacuna, como numa pausa). Em pausa, só vale ao continuar.
    /// </summary>
    public async Task<bool> RestartSegmentAsync()
    {
        if (IsPaused || _process is null)
            return true;
        _clock.Stop();
        await StopSegmentAsync();
        await ResolveAudioSourcesAsync();
        if (await StartSegmentAsync())
        {
            _clock.Start();
            return true;
        }
        IsPaused = true; // não subiu: fica como pausada, para o usuário tentar continuar
        return false;
    }

    /// <summary>Muda o volume do microfone sem cortar a gravação (comando ao vivo para o filtro do ffmpeg).</summary>
    public async Task SetMicVolumeAsync(int volume)
    {
        _micVolume = Math.Clamp(volume, 0, 200);
        var process = _process;
        if (process is null || !_micActive || process.HasExited)
            return;
        try
        {
            // Tecla "c" do ffmpeg: "<filtro> <tempo> <comando> <valor>"; -1 = agora
            await process.StandardInput.WriteAsync($"cvolume@mic -1 volume {VolumeText()}\n");
            await process.StandardInput.FlushAsync();
        }
        catch (Exception)
        {
            // o segmento acabou de fechar: o novo já usa o volume novo
        }
    }

    private string VolumeText() => (_micVolume / 100.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public async Task PauseAsync()
    {
        if (IsPaused || _process is null)
            return;
        _clock.Stop();
        IsPaused = true;
        await StopSegmentAsync();
    }

    public async Task<bool> ResumeAsync()
    {
        if (!IsPaused)
            return true;
        await ResolveAudioSourcesAsync(); // o microfone pode ter mudado durante a pausa
        if (!await StartSegmentAsync())
            return false;
        IsPaused = false;
        _clock.Start();
        return true;
    }

    /// <summary>Encerra e grava o arquivo final. Devolve o caminho, ou null se não houve nada para salvar.</summary>
    public async Task<string?> FinishAsync()
    {
        _clock.Stop();
        await StopSegmentAsync();

        try
        {
            var valid = _segments.Where(f => File.Exists(f) && new FileInfo(f).Length > 1024).ToList();
            if (valid.Count == 0)
                return null;

            var dir = AppSettings.Current.VideoFolder;
            Directory.CreateDirectory(dir);
            var output = Path.Combine(dir, $"LenoShot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.{Extension(Format)}");

            var list = Path.Combine(_tempDir, "list.txt");
            // Barras normais: o ffmpeg aceita também no Windows e evita escapes
            await File.WriteAllLinesAsync(list, valid.Select(f => $"file '{f.Replace('\\', '/').Replace("'", "'\\''")}'"));

            var args = new List<string> { "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", list };
            if (MaxDuration is { } max)
                args.AddRange(["-t", max.TotalSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)]);

            switch (Format)
            {
                case RecordFormat.WebM:
                    // VP9 em qualidade constante; "realtime" + cpu-used alto para não demorar demais
                    args.AddRange(["-c:v", "libvpx-vp9", "-b:v", "0", "-crf", "32", "-deadline", "realtime",
                        "-cpu-used", "8", "-row-mt", "1", "-pix_fmt", "yuv420p",
                        "-c:a", "libopus", "-b:a", "128k"]);
                    break;
                case RecordFormat.Gif:
                    // Paleta própria do vídeo (bem melhor que a paleta padrão), poucos quadros e altura limitada
                    args.AddRange(["-an", "-filter_complex",
                        $"fps={GifFps},scale=-2:'min(ih,{GifMaxHeight})':flags=lanczos,split[a][b];" +
                        "[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle",
                        "-loop", "0"]);
                    break;
                default:
                    args.AddRange(["-c", "copy", "-movflags", "+faststart"]);
                    break;
            }
            args.Add(output);

            var ok = await RunFfmpegAsync(args);
            return ok && File.Exists(output) ? output : null;
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>Descarta a gravação.</summary>
    public async Task CancelAsync()
    {
        _clock.Stop();
        await StopSegmentAsync();
        Cleanup();
    }

    public static string Extension(RecordFormat format) => format switch
    {
        RecordFormat.WebM => "webm",
        RecordFormat.Gif => "gif",
        _ => "mp4",
    };

    // ───────────── Segmentos ─────────────

    private async Task<bool> StartSegmentAsync()
    {
        var file = Path.Combine(_tempDir, $"seg{_segments.Count:000}.mkv");
        _log.Clear();

        var args = new List<string> { "-y", "-loglevel", "warning" };

        // Entrada 0: vídeo
        if (OperatingSystem.IsWindows())
        {
            // gdigrab: as coordenadas são da área de trabalho virtual (podem ser negativas)
            args.AddRange([.. InputQueue, "-f", "gdigrab", "-framerate", _fps.ToString(),
                "-offset_x", _area.X.ToString(), "-offset_y", _area.Y.ToString(),
                "-video_size", $"{_area.Width}x{_area.Height}", "-draw_mouse", "1", "-i", "desktop"]);
        }
        else
        {
            var display = Environment.GetEnvironmentVariable("DISPLAY") ?? ":0";
            args.AddRange([.. InputQueue, "-f", "x11grab", "-framerate", _fps.ToString(),
                "-video_size", $"{_area.Width}x{_area.Height}", "-draw_mouse", "1",
                "-i", $"{display}+{_area.X},{_area.Y}"]);
        }

        // Entradas seguintes: áudio (microfone e/ou o que sai nas caixas). Todo vídeo (menos GIF) leva
        // uma faixa de áudio — silenciosa se não houver fonte —, para os segmentos poderem ser emendados
        // mesmo se o microfone for ligado ou trocado no meio da gravação.
        var inputs = 0;
        var labels = new List<string>();
        var filters = new List<string>();
        _micActive = false;
        void AddAudioInput(string source)
        {
            if (OperatingSystem.IsWindows())
                args.AddRange([.. InputQueue, "-f", "dshow", "-audio_buffer_size", "50", "-i", $"audio={source}"]);
            else
                args.AddRange([.. InputQueue, "-f", "pulse", "-i", source]);
            inputs++;
        }
        if (_micSource is not null)
        {
            AddAudioInput(_micSource);
            filters.Add($"[{inputs}:a]volume@mic={VolumeText()}[m]");
            labels.Add("[m]");
            _micActive = true;
        }
        if (_systemSource is not null)
        {
            AddAudioInput(_systemSource);
            labels.Add($"[{inputs}:a]");
        }
        var hasAudio = Format != RecordFormat.Gif;
        if (hasAudio && labels.Count == 0)
        {
            args.AddRange(["-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo"]);
            inputs++;
            labels.Add($"[{inputs}:a]");
        }

        if (hasAudio)
        {
            if (labels.Count == 2)
                filters.Add($"{labels[0]}{labels[1]}amix=inputs=2:duration=longest:normalize=0[a]");
            else
                filters.Add($"{labels[0]}anull[a]");
            args.AddRange(["-filter_complex", string.Join(";", filters), "-map", "0:v", "-map", "[a]"]);
        }

        // Qualidade escolhida: reduz para a altura máxima (nunca amplia); a largura segue a proporção
        // e fica par (-2), como o yuv420p exige
        if (_maxHeight > 0 && _area.Height > _maxHeight)
            args.AddRange(["-vf", $"scale=-2:{_maxHeight}:flags=lanczos"]);

        args.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p"]);
        if (hasAudio)
            args.AddRange(["-c:a", "aac", "-b:a", "160k", "-ar", "48000", "-ac", "2"]);
        args.Add(file);

        var process = StartFfmpeg(args, redirectInput: true);
        if (process is null)
            return false;

        _process = process;
        lock (s_running) s_running.Add(process);
        _segments.Add(file);

        // Se o ffmpeg falhar logo no início (fonte inválida, X sem permissão…), não vai subir
        await Task.Delay(700);
        if (process.HasExited)
        {
            _process = null;
            return false;
        }
        return true;
    }

    private async Task StopSegmentAsync()
    {
        var process = _process;
        _process = null;
        if (process is null)
            return;

        try
        {
            if (!process.HasExited)
            {
                // "q" faz o ffmpeg fechar o arquivo direito (o arquivo fica válido)
                await process.StandardInput.WriteAsync("q");
                await process.StandardInput.FlushAsync();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                try { await process.WaitForExitAsync(cts.Token); }
                catch (OperationCanceledException) { process.Kill(); await process.WaitForExitAsync(); }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoShot] erro ao parar a gravação: {ex.Message}");
            try { if (!process.HasExited) process.Kill(); } catch { /* já encerrou */ }
        }
        finally
        {
            lock (s_running) s_running.Remove(process);
            process.Dispose();
        }
    }

    // ───────────── ffmpeg e áudio ─────────────

    private Process? StartFfmpeg(IEnumerable<string> args, bool redirectInput)
    {
        try
        {
            var psi = new ProcessStartInfo(FindFfmpeg() ?? "ffmpeg")
            {
                UseShellExecute = false,
                CreateNoWindow = true, // no Windows, sem isso abre uma janela de console
                RedirectStandardInput = redirectInput,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

            var process = Process.Start(psi);
            if (process is null)
                return null;

            // Precisa consumir a saída, senão o ffmpeg trava quando o buffer enche
            process.ErrorDataReceived += (_, e) => AppendLog(e.Data);
            process.OutputDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
            return process;
        }
        catch (Exception ex)
        {
            AppendLog(ex.Message);
            return null;
        }
    }

    private void AppendLog(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        lock (_log)
        {
            _log.AppendLine(line);
            if (_log.Length > 2000)
                _log.Remove(0, _log.Length - 2000);
        }
    }

    private async Task<bool> RunFfmpegAsync(IEnumerable<string> args)
    {
        var process = StartFfmpeg(args, redirectInput: false);
        if (process is null)
            return false;
        using (process)
        {
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
    }

    private async Task ResolveAudioSourcesAsync()
    {
        _micSource = _systemSource = null;
        Warning = null;
        if (OperatingSystem.IsWindows())
        {
            await ResolveWindowsAudioSourcesAsync();
            return;
        }

        if (_mic)
        {
            _micSource = !string.IsNullOrEmpty(_micDevice)
                ? _micDevice
                : (await SystemIntegration.RunAsync("pactl", ["get-default-source"]))?.Trim();
            if (string.IsNullOrEmpty(_micSource))
            {
                _micSource = null;
                Warning = "Microfone não encontrado — gravando sem ele.";
            }
        }

        if (_system)
        {
            var sink = (await SystemIntegration.RunAsync("pactl", ["get-default-sink"]))?.Trim();
            if (string.IsNullOrEmpty(sink))
                Warning = (Warning is null ? "" : Warning + " ") + "Áudio do computador não encontrado — gravando sem ele.";
            else
                _systemSource = sink + ".monitor";
        }
    }

    // Dispositivos DirectShow que entregam o que sai nas caixas (precisam estar ativados no Windows)
    private static readonly string[] LoopbackNames =
        ["stereo mix", "mixagem estéreo", "mixagem estereo", "mixage stéréo", "mezcla estéreo",
         "stereomix", "what u hear", "wave out", "virtual-audio-capturer", "cable output"];

    internal static bool IsLoopback(string device) =>
        LoopbackNames.Any(n => device.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// No Windows o áudio vem do DirectShow: o microfone é o primeiro dispositivo de entrada; o
    /// áudio do computador precisa de um dispositivo de loopback ("Mixagem estéreo" ou similar).
    /// </summary>
    private async Task ResolveWindowsAudioSourcesAsync()
    {
        if (!_mic && !_system)
            return;

        var devices = await ListDirectShowAudioDevicesAsync();
        if (_mic)
        {
            _micSource = _micDevice is not null && devices.Contains(_micDevice)
                ? _micDevice
                : devices.FirstOrDefault(d => !IsLoopback(d));
            if (_micSource is null)
                Warning = "Microfone não encontrado — gravando sem ele.";
        }

        if (_system)
        {
            _systemSource = devices.FirstOrDefault(IsLoopback);
            if (_systemSource is null)
                Warning = (Warning is null ? "" : Warning + " ") +
                          "Áudio do PC indisponível: ative a \"Mixagem estéreo\" no Windows — gravando sem ele.";
        }
    }

    /// <summary>Nomes dos dispositivos de áudio do DirectShow, como o ffmpeg os lista.</summary>
    internal static async Task<List<string>> ListDirectShowAudioDevicesAsync()
    {
        var devices = new List<string>();
        try
        {
            var psi = new ProcessStartInfo(FindFfmpeg() ?? "ffmpeg")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var arg in new[] { "-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy" })
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process is null)
                return devices;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var output = await process.StandardError.ReadToEndAsync();
            await stdout;
            await process.WaitForExitAsync();

            // Formato novo: [dshow @ ...] "Nome" (audio)
            // Formato antigo: uma seção "DirectShow audio devices" seguida de [dshow @ ...]  "Nome"
            var inAudioSection = false;
            foreach (var line in output.Split('\n'))
            {
                if (line.Contains("DirectShow audio devices", StringComparison.OrdinalIgnoreCase))
                    inAudioSection = true;
                else if (line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase))
                    inAudioSection = false;

                if (line.Contains("Alternative name", StringComparison.OrdinalIgnoreCase))
                    continue;
                var start = line.IndexOf('"');
                var end = line.LastIndexOf('"');
                if (start < 0 || end <= start)
                    continue;
                if (line.Contains("(audio)", StringComparison.Ordinal) || (inAudioSection && !line.Contains("(video)")))
                    devices.Add(line[(start + 1)..end]);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoShot] não foi possível listar os dispositivos de áudio: {ex.Message}");
        }
        return devices;
    }

    private void Cleanup()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoShot] não foi possível limpar {_tempDir}: {ex.Message}");
        }
    }
}
