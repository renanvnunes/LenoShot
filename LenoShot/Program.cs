using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using LenoShot.Services;

namespace LenoShot;

internal static class Program
{
    [DllImport("libc", EntryPoint = "unsetenv")]
    private static extern int UnsetEnv(string name);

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

        // Se já existe uma instância rodando, só repassa o comando e sai.
        if (SingleInstance.TrySendToRunningInstance(command))
            return 0;

        App.StartupCommand = command;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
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
