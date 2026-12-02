using System.Diagnostics;
using System.Text.RegularExpressions;
using LenoShot.Services;

namespace LenoShot.Recording;

/// <summary>Descobre as câmeras do computador e abre uma delas com o ffmpeg, entregando quadros JPEG por um pipe.</summary>
public static class CameraSource
{
    public sealed record Device(string Name, string Id);

    /// <summary>Câmeras disponíveis. No Linux são os nós /dev/video* de captura; no Windows, os dispositivos DirectShow.</summary>
    public static async Task<List<Device>> ListAsync()
    {
        var list = new List<Device>();
        if (OperatingSystem.IsWindows())
        {
            var psi = Start(["-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy"]);
            using var process = Process.Start(psi);
            if (process is null)
                return list;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var text = await process.StandardError.ReadToEndAsync();
            await stdout;
            await process.WaitForExitAsync();
            foreach (Match m in Regex.Matches(text, "\"([^\"]+)\"\\s+\\(video\\)"))
                list.Add(new Device(m.Groups[1].Value, m.Groups[1].Value));
            return list;
        }

        const string root = "/sys/class/video4linux";
        if (!Directory.Exists(root))
            return list;
        foreach (var dir in Directory.GetDirectories(root, "video*").OrderBy(d => d, StringComparer.Ordinal))
        {
            try
            {
                // Cada câmera costuma ter mais de um nó; só o de índice 0 entrega imagem
                var index = File.Exists(Path.Combine(dir, "index")) ? File.ReadAllText(Path.Combine(dir, "index")).Trim() : "0";
                if (index != "0")
                    continue;
                var name = File.Exists(Path.Combine(dir, "name")) ? File.ReadAllText(Path.Combine(dir, "name")).Trim() : Path.GetFileName(dir);
                list.Add(new Device(name, "/dev/" + Path.GetFileName(dir)));
            }
            catch (IOException)
            {
                // nó indisponível: ignora
            }
        }
        return list;
    }

    /// <summary>Abre a câmera; o stdout do processo são JPEGs em sequência (ver <see cref="Mjpeg"/>).</summary>
    public static Process? Open(Device device, bool withSize)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error" };

        if (OperatingSystem.IsWindows())
        {
            if (withSize)
                args.AddRange(["-video_size", "640x480", "-framerate", "30"]);
            args.AddRange(["-f", "dshow", "-i", $"video={device.Id}"]);
        }
        else
        {
            args.AddRange(["-f", "v4l2"]);
            if (withSize)
                args.AddRange(["-video_size", "640x480", "-framerate", "30"]);
            args.AddRange(["-i", device.Id]);
        }

        args.AddRange(["-an", "-vf", "fps=30", "-q:v", "6", "-f", "image2pipe", "-c:v", "mjpeg", "-"]);
        try
        {
            return Process.Start(Start(args));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static ProcessStartInfo Start(IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(ScreenRecorder.FindFfmpeg() ?? "ffmpeg")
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
}
