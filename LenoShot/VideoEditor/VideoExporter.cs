using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using LenoShot.Recording;

namespace LenoShot.VideoEditor;

/// <summary>Escolhas de exportação.</summary>
/// <param name="MaxHeight">Altura máxima (0 = original); nunca amplia.</param>
/// <param name="Quality">0 = alta, 1 = média, 2 = baixa.</param>
/// <param name="Speed">Fator de velocidade (1 = normal).</param>
public sealed record ExportOptions(RecordFormat Format, int MaxHeight = 0, int Quality = 0, double Speed = 1, bool Mute = false);

/// <summary>Gera o vídeo editado com o ffmpeg: corta, remove trechos, queima anotações e efeitos.</summary>
public static class VideoExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string N(double v) => v.ToString("0.###", Inv);

    /// <summary>Nome livre ao lado do original: "video_editado.mp4", "video_editado_2.mp4"…</summary>
    public static string SuggestOutput(string input, RecordFormat format)
    {
        var dir = Path.GetDirectoryName(input) ?? ".";
        var name = Path.GetFileNameWithoutExtension(input);
        var ext = ScreenRecorder.Extension(format);
        var path = Path.Combine(dir, $"{name}_editado.{ext}");
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(dir, $"{name}_editado_{i}.{ext}");
        return path;
    }

    /// <summary>
    /// Exporta. <paramref name="kept"/> são os trechos mantidos (em segundos do original, dentro do corte) e a velocidade de cada um.
    /// <paramref name="progress"/> recebe 0..1. Devolve null se deu certo, senão a mensagem do ffmpeg.
    /// Precisa rodar na thread da interface (as anotações são renderizadas com o Avalonia).
    /// </summary>
    public static async Task<string?> ExportAsync(string input, string output, VideoInfo info, double trimStart,
        double trimEnd, IReadOnlyList<(double Start, double End, double Speed)> kept, IReadOnlyList<VideoAnnotation> annotations,
        ExportOptions options, IProgress<double> progress, CancellationToken cancel)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"LenoShot-edit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var duration = Math.Max(0.1, trimEnd - trimStart);
            var speed = Math.Clamp(options.Speed, 0.25, 8);
            var format = options.Format;

            // Só as anotações que cruzam o corte; tempos relativos ao início do corte
            var items = annotations
                .Where(a => a.End > trimStart && a.Start < trimEnd && a.Points.Count > 0)
                .ToList();

            var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-nostats", "-progress", "pipe:1",
                "-ss", N(trimStart), "-t", N(duration), "-i", input };

            // Cada anotação desenhada vira um PNG transparente do tamanho do vídeo
            var pngInputs = new Dictionary<VideoAnnotation, int>();
            var nextInput = 1;
            foreach (var a in items.Where(a => a.IsDrawing))
            {
                var png = Path.Combine(tempDir, $"a{nextInput}.png");
                RenderPng(a, info.Width, info.Height, png);
                args.AddRange(["-loop", "1", "-framerate", N(Math.Max(1, info.Fps)), "-t", N(duration), "-i", png]);
                pngInputs[a] = nextInput++;
            }

            var graph = new StringBuilder();
            var current = "0:v";
            var step = 0;
            foreach (var a in items)
            {
                var from = N(Math.Max(0, a.Start - trimStart));
                var to = N(a.End - trimStart);
                var enable = $"enable='between(t,{from},{to})'";
                var next = $"v{++step}";

                // Fade-in/out nas pontas; só onde o elemento realmente começa/termina dentro do corte
                var fl = a.FadeLength;
                var fade = new StringBuilder("format=rgba");
                if (fl > 0.001 && a.Start >= trimStart)
                    fade.Append($",fade=t=in:st={from}:d={N(fl)}:alpha=1");
                if (fl > 0.001 && a.End <= trimEnd)
                    fade.Append($",fade=t=out:st={N(a.End - trimStart - fl)}:d={N(fl)}:alpha=1");

                if (a.IsDrawing)
                {
                    graph.Append($"[{pngInputs[a]}:v]{fade}[f{step}];");
                    graph.Append($"[{current}][f{step}]overlay=0:0:{enable}:eof_action=pass[{next}];");
                }
                else
                {
                    var (x, y, w, h) = a.EffectRegion(info.Width, info.Height);
                    string effect;
                    if (a.Tool == VideoTool.Pixelate)
                    {
                        // Reduz para blocos de ~12 px e amplia sem suavizar: não dá para "desfazer"
                        var sw = Math.Max(2, w / 12);
                        var sh = Math.Max(2, h / 12);
                        effect = $"scale={sw}:{sh}:flags=area,scale={w}:{h}:flags=neighbor";
                    }
                    else
                    {
                        var radius = Math.Clamp(Math.Min(w, h) / 8, 1, 30);
                        effect = $"boxblur=luma_radius={radius}:luma_power=3";
                    }
                    graph.Append($"[{current}]split[b{step}a][b{step}b];" +
                                 $"[b{step}b]crop={w}:{h}:{x}:{y},{effect},{fade}[b{step}c];" +
                                 $"[b{step}a][b{step}c]overlay={x}:{y}:{enable}[{next}];");
                }
                current = next;
            }

            // Trechos mantidos e velocidades: cada trecho vira um pedaço (trim) com a sua velocidade,
            // e os pedaços são emendados (concat)
            var rel = kept.Select(k => (S: k.Start - trimStart, E: k.End - trimStart, V: k.Speed * speed)).ToList();
            var hasCuts = rel.Count != 1 || rel[0].S > 0.01 || rel[0].E < duration - 0.01;
            var generic = hasCuts || rel.Any(k => Math.Abs(k.V - speed) > 0.001);
            var outDuration = Math.Max(0.1, rel.Sum(k => (k.E - k.S) / k.V));
            var audio = info.HasAudio && !options.Mute && format != RecordFormat.Gif;
            var audioMap = "0:a?";

            if (generic)
            {
                var n = rel.Count;
                var vsrc = Enumerable.Range(0, n).Select(i => $"[vs{i}]").ToList();
                graph.Append(n == 1 ? $"[{current}]null{vsrc[0]};" : $"[{current}]split={n}{string.Concat(vsrc)};");
                if (audio)
                {
                    var asrc = Enumerable.Range(0, n).Select(i => $"[as{i}]").ToList();
                    graph.Append(n == 1 ? $"[0:a]anull{asrc[0]};" : $"[0:a]asplit={n}{string.Concat(asrc)};");
                }
                for (var i = 0; i < n; i++)
                {
                    var (s0, e0, v0) = rel[i];
                    graph.Append($"[vs{i}]trim=start={N(s0)}:end={N(e0)},setpts=(PTS-STARTPTS)/{N(v0)}[vp{i}];");
                    if (audio)
                        graph.Append($"[as{i}]atrim=start={N(s0)}:end={N(e0)},asetpts=PTS-STARTPTS{Tempo(v0)}[ap{i}];");
                }
                for (var i = 0; i < n; i++)
                    graph.Append(audio ? $"[vp{i}][ap{i}]" : $"[vp{i}]");
                graph.Append($"concat=n={n}:v=1:a={(audio ? 1 : 0)}{(audio ? "[vc][a]" : "[vc]")};");
                current = "vc";
                if (audio)
                    audioMap = "[a]";
            }
            else if (Math.Abs(speed - 1) > 0.001)
            {
                graph.Append($"[{current}]setpts=PTS/{N(speed)}[vs];");
                current = "vs";
                if (audio)
                {
                    graph.Append($"[0:a]anull{Tempo(speed)}[a];");
                    audioMap = "[a]";
                }
            }
            if (options.MaxHeight > 0 && info.Height > options.MaxHeight)
            {
                graph.Append($"[{current}]scale=-2:{options.MaxHeight}:flags=lanczos[vr];");
                current = "vr";
            }

            if (format == RecordFormat.Gif)
            {
                graph.Append($"[{current}]fps={ScreenRecorder.GifFps},scale=-2:'min(ih,{ScreenRecorder.GifMaxHeight})':flags=lanczos,split[ga][gb];" +
                             "[ga]palettegen=stats_mode=diff[gp];" +
                             "[gb][gp]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle[v]");
            }
            else
            {
                graph.Append($"[{current}]format=yuv420p[v]");
            }

            args.AddRange(["-filter_complex", graph.ToString().TrimEnd(';'), "-map", "[v]"]);

            var crf = options.Quality switch { 0 => 0, 1 => 1, _ => 2 };
            switch (format)
            {
                case RecordFormat.Gif:
                    args.AddRange(["-an", "-loop", "0"]);
                    break;
                case RecordFormat.WebM:
                    if (audio) args.AddRange(["-map", audioMap, "-c:a", "libopus", "-b:a", "128k"]);
                    else args.Add("-an");
                    args.AddRange(["-c:v", "libvpx-vp9", "-b:v", "0", "-crf", new[] { "26", "31", "38" }[crf],
                        "-deadline", "good", "-cpu-used", "5", "-row-mt", "1"]);
                    break;
                default:
                    if (audio) args.AddRange(["-map", audioMap, "-c:a", "aac", "-b:a", "160k"]);
                    else args.Add("-an");
                    args.AddRange(["-c:v", "libx264", "-preset", "medium", "-crf", new[] { "18", "23", "28" }[crf],
                        "-movflags", "+faststart"]);
                    break;
            }
            args.AddRange(["-t", N(outDuration), output]);

            if (Environment.GetEnvironmentVariable("LENOSHOT_DEBUG") == "1")
                Console.Error.WriteLine($"[LenoShot] export: {string.Join(' ', args.Select(a => a.Contains(' ') || a.Contains(';') ? $"\"{a}\"" : a))}");

            return await RunAsync(args, outDuration, progress, cancel);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { /* temporário */ }
        }
    }

    /// <summary>Filtros de áudio para mudar a velocidade (atempo aceita de 0,5 a 2 por vez).</summary>
    private static string Tempo(double factor)
    {
        if (Math.Abs(factor - 1) < 0.001)
            return "";
        var sb = new StringBuilder();
        var rest = factor;
        while (rest > 2.0001) { sb.Append(",atempo=2"); rest /= 2; }
        while (rest < 0.4999) { sb.Append(",atempo=0.5"); rest /= 0.5; }
        if (Math.Abs(rest - 1) > 0.001)
            sb.Append($",atempo={N(rest)}");
        return sb.ToString();
    }

    private static void RenderPng(VideoAnnotation annotation, int width, int height, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
            annotation.Draw(ctx, preview: false, selected: false);
        using var file = File.Create(path);
        bitmap.Save(file, new PngBitmapEncoderOptions());
    }

    private static async Task<string?> RunAsync(List<string> args, double duration, IProgress<double> progress,
        CancellationToken cancel)
    {
        var psi = new ProcessStartInfo(ScreenRecorder.FindFfmpeg() ?? "ffmpeg")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var process = Process.Start(psi);
        if (process is null)
            return "Não foi possível iniciar o ffmpeg";

        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null && errors.Length < 3000)
                errors.AppendLine(e.Data);
        };
        process.BeginErrorReadLine();

        process.OutputDataReceived += (_, e) =>
        {
            // "out_time_us=1234567" (microssegundos já processados)
            if (e.Data is { } line && line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(12), out var us) && us >= 0)
                progress.Report(Math.Clamp(us / 1_000_000.0 / duration, 0, 1));
        };
        process.BeginOutputReadLine();

        try
        {
            await process.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { /* já encerrou */ }
            return "Cancelado";
        }

        if (process.ExitCode != 0)
            return errors.Length > 0 ? errors.ToString().Trim() : $"ffmpeg terminou com erro {process.ExitCode}";
        return null;
    }
}
