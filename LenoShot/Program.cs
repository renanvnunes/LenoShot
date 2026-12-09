using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using LenoShot.Services;

namespace LenoShot;

internal static class Program
{
    [DllImport("libc", EntryPoint = "unsetenv")]
    private static extern int UnsetEnv(string name);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Comandos que recebem arquivos (um por argumento, vindos do gerenciador de arquivos).</summary>
    private static readonly string[] FileCommands = ["edit-image", "convert-image", "copy-base64"];

    [STAThread]
    public static int Main(string[] args)
    {
        // No Linux, o X11 do Avalonia conecta no gerenciador de sessão (ICE) quando
        // SESSION_MANAGER está definido; se ele não responde (comum no autostart do login)
        // o processo morre com "ICE default IO error handler". O app não precisa disso.
        if (OperatingSystem.IsLinux())
        {
            try { UnsetEnv("SESSION_MANAGER"); } catch { /* sem libc: segue */ }
        }

        var command = args.Length > 0 ? string.Join(' ', args) : "daemon";

        // Comandos com arquivos: um caminho por linha, já absoluto (a instância em execução tem
        // outra pasta atual). Aceita também URIs file:// (alguns gerenciadores mandam assim).
        if (args.Length > 0 && FileCommands.Contains(args[0]))
            command = string.Join('\n', [args[0], .. args.Skip(1).Select(ToLocalPath).Where(p => p.Length > 0)]);

        // Usado pelo empacotamento: gera os ícones e sai, sem abrir o app
        if (args is ["--export-icons", var dir])
        {
            BuildAvaloniaApp().SetupWithoutStarting();
            AccentTheme.UseDefault(); // o pacote sempre leva o ícone padrão, não a cor de quem empacota
            SystemIntegration.ExportIcons(dir);
            return 0;
        }

        // Gera o ícone do Windows (.ico); usado para atualizar packaging/LenoShot.ico
        if (args is ["--export-ico", var file])
        {
            BuildAvaloniaApp().SetupWithoutStarting();
            SystemIntegration.ExportIco(file);
            return 0;
        }

        // Windows: este processo foi aberto pelo Explorer e pode trazer janelas para a frente;
        // passa essa permissão à instância em execução (senão o editor abre atrás do Explorer).
        if (OperatingSystem.IsWindows())
        {
            try { AllowSetForegroundWindow(-1); } catch { /* sem user32: segue */ }
        }

        // Se já existe uma instância rodando, só repassa o comando e sai.
        if (SingleInstance.TrySendToRunningInstance(command))
            return 0;

        // Vários arquivos com o app fechado (o Explorer abre um processo por arquivo): só o primeiro
        // processo inicia o app; os outros esperam ele ficar pronto e repassam o comando a ele.
        using var startup = new Mutex(false, $"LenoShot-startup-{Environment.UserName}");
        var first = false;
        try { first = startup.WaitOne(0); } catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            for (var i = 0; i < 60; i++)
            {
                Thread.Sleep(100);
                if (SingleInstance.TrySendToRunningInstance(command))
                    return 0;
            }
        }

        App.StartupCommand = command;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static string ToLocalPath(string arg)
    {
        arg = arg.Trim().Trim('"');
        if (arg.Length == 0)
            return "";
        try
        {
            if (arg.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(arg, UriKind.Absolute, out var uri))
                return uri.LocalPath;
            return Path.GetFullPath(arg);
        }
        catch
        {
            return arg;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            // WithInterFont só registra a fonte; isto a torna a padrão de todo o app
            // (sem isso as janelas usam a fonte do sistema, que não tem os pesos finos).
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            .LogToTrace();
}
