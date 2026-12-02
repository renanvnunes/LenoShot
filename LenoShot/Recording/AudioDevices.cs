using System.Diagnostics;

namespace LenoShot.Recording;

/// <summary>Lista os microfones do computador (PulseAudio/PipeWire no Linux, DirectShow no Windows).</summary>
public static class AudioDevices
{
    /// <param name="Id">Nome da fonte (pactl) ou do dispositivo (dshow); null = o padrão do sistema.</param>
    public sealed record Mic(string? Id, string Name);

    public static async Task<List<Mic>> ListMicsAsync()
    {
        var list = new List<Mic> { new(null, "Padrão do sistema") };
        if (OperatingSystem.IsWindows())
        {
            foreach (var name in await ScreenRecorder.ListDirectShowAudioDevicesAsync())
                if (!ScreenRecorder.IsLoopback(name))
                    list.Add(new Mic(name, name));
            return list;
        }

        try
        {
            // LC_ALL=C: os rótulos "Name:" e "Description:" saem sempre em inglês
            var psi = new ProcessStartInfo("pactl") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            psi.Environment["LC_ALL"] = "C";
            psi.ArgumentList.Add("list");
            psi.ArgumentList.Add("sources");
            using var process = Process.Start(psi);
            if (process is null)
                return list;
            var text = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();

            string? name = null;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("Name:", StringComparison.Ordinal))
                    name = line[5..].Trim();
                else if (line.StartsWith("Description:", StringComparison.Ordinal) && name is not null)
                {
                    // ".monitor" é o que sai nas caixas, não um microfone
                    if (!name.EndsWith(".monitor", StringComparison.Ordinal))
                        list.Add(new Mic(name, line[12..].Trim()));
                    name = null;
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoShot] não foi possível listar os microfones: {ex.Message}");
        }
        return list;
    }
}
