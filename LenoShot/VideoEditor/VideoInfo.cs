using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using LenoShot.Recording;

namespace LenoShot.VideoEditor;

/// <summary>Dados básicos de um vídeo, lidos da saída do "ffmpeg -i" (não depende do ffprobe).</summary>
public sealed record VideoInfo(double Duration, int Width, int Height, double Fps, bool HasAudio)
{
    public static async Task<VideoInfo?> ProbeAsync(string path)
    {
        try
        {
            var psi = new ProcessStartInfo(ScreenRecorder.FindFfmpeg() ?? "ffmpeg")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var a in new[] { "-hide_banner", "-i", path })
                psi.ArgumentList.Add(a);

            using var process = Process.Start(psi);
            if (process is null)
                return null;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var text = await process.StandardError.ReadToEndAsync();
            await stdout;
            await process.WaitForExitAsync();
            return Parse(text);
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static VideoInfo? Parse(string text)
    {
        var video = Regex.Match(text, @"Stream #\S+.*?Video:.*?(?<w>\d{2,5})x(?<h>\d{2,5})");
        if (!video.Success)
            return null;

        var duration = 0.0;
        var d = Regex.Match(text, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
        if (d.Success)
            duration = int.Parse(d.Groups[1].Value) * 3600 + int.Parse(d.Groups[2].Value) * 60 +
                       double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture);

        var fps = 30.0;
        var f = Regex.Match(text, @"(\d+(?:\.\d+)?)\s*fps");
        if (f.Success)
            fps = Math.Clamp(double.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture), 1, 120);

        return new VideoInfo(duration, int.Parse(video.Groups["w"].Value), int.Parse(video.Groups["h"].Value),
            fps, Regex.IsMatch(text, @"Stream #\S+.*?Audio:"));
    }
}
