using LenoShot.Recording;
using LenoShot.Services;

namespace LenoShot.VideoEditor;

public static class VideoEditorLauncher
{
    /// <summary>
    /// Lê o vídeo e abre o editor; avisa se o ffmpeg não existe ou o arquivo não é um vídeo.
    /// <paramref name="fromRecording"/>: acabou de ser gravado, então o editor oferece descartá-lo.
    /// </summary>
    public static async Task OpenAsync(string path, bool fromRecording = false)
    {
        if (!File.Exists(path))
        {
            SystemIntegration.Notify("Vídeo não encontrado", path);
            return;
        }
        if (!ScreenRecorder.IsFfmpegAvailable())
        {
            SystemIntegration.Notify("ffmpeg não encontrado", "O editor de vídeo precisa do ffmpeg instalado");
            return;
        }

        var info = await VideoInfo.ProbeAsync(path);
        if (info is null || info.Duration <= 0)
        {
            SystemIntegration.Notify("Não foi possível abrir o vídeo", path);
            return;
        }

        new VideoEditorWindow(path, info, fromRecording).Show();
    }
}
