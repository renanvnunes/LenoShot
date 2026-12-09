using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;

namespace LenoShot.Services;

/// <summary>
/// Itens do LenoShot no menu do botão direito sobre imagens: "Editar com LenoShot",
/// "Converter imagem…" e "Copiar como Base64".
/// <list type="bullet">
/// <item>Linux: extensão do Nautilus (python3-nautilus) ou, sem ela, scripts do Nautilus; ações do
/// Nemo; menu de serviço do Dolphin; e "Abrir com → LenoShot" em qualquer gerenciador.</item>
/// <item>Windows: submenu em HKCU\Software\Classes\SystemFileAssociations (no Windows 11 fica em
/// "Mostrar mais opções").</item>
/// </list>
/// Tudo por usuário, refeito a cada início (o caminho do app pode mudar) e removido ao desligar a opção.
/// </summary>
public static class FileManagerIntegration
{
    private static readonly (string Key, string Label, string Command)[] Actions =
    [
        ("edit", "Editar com LenoShot", "edit-image"),
        ("convert", "Converter imagem…", "convert-image"),
        ("base64", "Copiar como Base64", "copy-base64"),
    ];

    /// <summary>Aplica a configuração atual (instala ou remove). Seguro para chamar a cada início.</summary>
    public static void Apply() => Apply(AppSettings.Current.FileManagerIntegration);

    public static void Apply(bool enabled)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                ApplyWindows(enabled);
            else
                ApplyLinux(enabled);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoShot] integração com o gerenciador de arquivos: {ex.Message}");
        }
    }

    // ───────────── Linux ─────────────

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Share => Path.Combine(Home, ".local", "share");

    private static string OpenWithFile => Path.Combine(Share, "applications", "LenoShot-image.desktop");
    private static string NautilusExtension => Path.Combine(Share, "nautilus-python", "extensions", "lenoshot.py");
    private static string NautilusScripts => Path.Combine(Share, "nautilus", "scripts", "LenoShot");
    private static string NemoActions => Path.Combine(Share, "nemo", "actions");
    private static string DolphinMenu6 => Path.Combine(Share, "kio", "servicemenus", "lenoshot.desktop");
    private static string DolphinMenu5 => Path.Combine(Share, "kservices5", "ServiceMenus", "lenoshot.desktop");

    private static string MimeList => string.Join(';', ImageIO.InputMimeTypes) + ";";

    private static void ApplyLinux(bool enabled)
    {
        var launcher = LinuxLauncher();
        if (!enabled || launcher is null)
        {
            RemoveLinux();
            return;
        }

        // "Abrir com → LenoShot" (qualquer gerenciador de arquivos). NoDisplay: não aparece no menu de apps.
        Write(OpenWithFile, $"""
            [Desktop Entry]
            Type=Application
            Name=LenoShot
            GenericName=Editor de imagem
            Comment=Editar a imagem com as ferramentas do LenoShot
            Exec={launcher} edit-image %F
            TryExec={launcher}
            Icon=LenoShot
            Terminal=false
            NoDisplay=true
            MimeType={MimeList}
            StartupWMClass=LenoShot
            Actions=convert;base64;

            [Desktop Action convert]
            Name=Converter imagem…
            Exec={launcher} convert-image %F

            [Desktop Action base64]
            Name=Copiar como Base64
            Exec={launcher} copy-base64 %F

            """);
        _ = SystemIntegration.Run("update-desktop-database", [Path.GetDirectoryName(OpenWithFile)!]);

        // Nautilus: com o python3-nautilus, submenu direto no botão direito; sem ele, scripts
        // (submenu "Scripts"). Só um dos dois, para não duplicar.
        if (HasNautilusPython())
        {
            var changed = Write(NautilusExtension, NautilusExtensionSource(launcher));
            DeleteDirectory(NautilusScripts);
            if (changed)
                AskRestartNautilus();
        }
        else if (HasProgram("nautilus"))
        {
            DeleteFile(NautilusExtension);
            foreach (var (_, label, command) in Actions)
                WriteExecutable(Path.Combine(NautilusScripts, label.TrimEnd('…')), $"""
                    #!/bin/sh
                    # Gerado pelo LenoShot
                    set -f
                    IFS='
                    '
                    exec {Quote(launcher)} {command} $NAUTILUS_SCRIPT_SELECTED_FILE_PATHS

                    """);
        }
        else
        {
            DeleteFile(NautilusExtension);
            DeleteDirectory(NautilusScripts);
        }

        // Nemo (Cinnamon)
        if (HasProgram("nemo"))
            foreach (var (key, label, command) in Actions)
                Write(Path.Combine(NemoActions, $"lenoshot-{key}.nemo_action"), $"""
                    [Nemo Action]
                    Name={label}
                    Comment={label}
                    Exec={launcher} {command} %F
                    Icon-Name=LenoShot
                    Selection={(command == "copy-base64" ? "s" : "notnone")}
                    Mimetypes={MimeList}

                    """);
        else
            DeleteNemo();

        // Dolphin (KDE): submenu "LenoShot". O KF6 exige o arquivo executável.
        if (HasProgram("dolphin"))
        {
            var menu = "[Desktop Entry]\nType=Service\n" +
                       $"MimeType={MimeList}\n" +
                       $"Actions={string.Join(';', Actions.Select(a => a.Key))};\n" +
                       "X-KDE-Submenu=LenoShot\nX-KDE-ServiceTypes=KonqPopupMenu/Plugin\n" +
                       string.Concat(Actions.Select(a =>
                           $"\n[Desktop Action {a.Key}]\nName={a.Label}\nIcon=LenoShot\nExec={launcher} {a.Command} %F\n"));
            WriteExecutable(DolphinMenu6, menu);
            Write(DolphinMenu5, menu);
        }
        else
        {
            DeleteFile(DolphinMenu6);
            DeleteFile(DolphinMenu5);
        }
    }

    /// <summary>
    /// Comando que os itens chamam: o lançador instalado (/usr/bin ou ~/.local/bin) ou, num build
    /// de desenvolvimento sem ele, o próprio executável em execução (para dar para testar o menu).
    /// Ao rodar a versão instalada de novo, os itens voltam a apontar para ela.
    /// </summary>
    private static string? LinuxLauncher()
    {
        if (File.Exists(SystemIntegration.LauncherPath))
            return SystemIntegration.LauncherPath;
        // "dotnet LenoShot.dll" não serve como comando; só o executável do app
        return Environment.ProcessPath is { } exe && Path.GetFileNameWithoutExtension(exe) == "LenoShot" ? exe : null;
    }

    private static void RemoveLinux()
    {
        DeleteFile(OpenWithFile);
        DeleteFile(NautilusExtension);
        DeleteDirectory(NautilusScripts);
        DeleteNemo();
        DeleteFile(DolphinMenu6);
        DeleteFile(DolphinMenu5);
    }

    private static void DeleteNemo()
    {
        foreach (var (key, _, _) in Actions)
            DeleteFile(Path.Combine(NemoActions, $"lenoshot-{key}.nemo_action"));
    }

    /// <summary>
    /// Extensão Python do Nautilus: submenu "LenoShot" ao clicar com o direito em imagens locais.
    /// Funciona com a API 4.0 (Nautilus 43+) e 3.0 (anteriores).
    /// </summary>
    private static string NautilusExtensionSource(string launcher)
    {
        var mimes = string.Join(", ", ImageIO.InputMimeTypes.Select(m => JsonSerializer.Serialize(m, LenoShotJson.Default.String)));
        var actions = string.Join(",\n    ", Actions.Select(a =>
            $"({JsonSerializer.Serialize(a.Key, LenoShotJson.Default.String)}, {JsonSerializer.Serialize(a.Label, LenoShotJson.Default.String)}, {JsonSerializer.Serialize(a.Command, LenoShotJson.Default.String)})"));
        return $$"""
            # LenoShot: itens no menu do botão direito do Nautilus sobre imagens.
            # Gerado pelo LenoShot a cada início; desligue em Configurações → Imagens.
            import os

            import gi

            try:
                gi.require_version("Nautilus", "4.0")
            except ValueError:
                gi.require_version("Nautilus", "3.0")
            from gi.repository import GLib, GObject, Nautilus

            LAUNCHER = {{JsonSerializer.Serialize(launcher, LenoShotJson.Default.String)}}
            MIMES = {{{mimes}}}
            ACTIONS = [
                {{actions}}
            ]


            class LenoShotMenu(GObject.GObject, Nautilus.MenuProvider):
                def get_file_items(self, *args):
                    files = args[-1]  # API 3.0: (window, files); 4.0: (files)
                    if not os.path.exists(LAUNCHER):  # LenoShot desinstalado
                        return []
                    paths = []
                    for f in files:
                        if f.get_uri_scheme() != "file" or f.is_directory() or f.get_mime_type() not in MIMES:
                            return []
                        location = f.get_location()
                        path = location.get_path() if location else None
                        if not path:
                            return []
                        paths.append(path)
                    if not paths:
                        return []

                    top = Nautilus.MenuItem(name="LenoShot::Menu", label="LenoShot", icon="LenoShot")
                    submenu = Nautilus.Menu()
                    top.set_submenu(submenu)
                    for key, label, command in ACTIONS:
                        if command == "copy-base64" and len(paths) != 1:
                            continue
                        item = Nautilus.MenuItem(name="LenoShot::" + key, label=label)
                        item.connect("activate", self._run, command, paths)
                        submenu.append_item(item)
                    return [top]

                def get_background_items(self, *args):
                    return []

                def _run(self, _item, command, paths):
                    # spawn_async sem DO_NOT_REAP_CHILD: o GLib recolhe o processo ao terminar
                    GLib.spawn_async([LAUNCHER, command] + paths)

            """;
    }

    private static bool HasNautilusPython() =>
        new[] { "/usr/lib/x86_64-linux-gnu", "/usr/lib/aarch64-linux-gnu", "/usr/lib64", "/usr/lib" }
            .SelectMany(lib => new[] { "nautilus/extensions-4", "nautilus/extensions-3.0" }.Select(d => Path.Combine(lib, d, "libnautilus-python.so")))
            .Any(File.Exists);

    private static bool HasProgram(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin")
            .Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, name)));

    private static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    /// <summary>Grava só se mudou (evita reescrever a cada início e acordar os gerenciadores à toa).</summary>
    private static bool Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && File.ReadAllText(path) == content)
            return false;
        File.WriteAllText(path, content);
        return true;
    }

    /// <summary>
    /// O Nautilus só carrega extensões ao iniciar: se ele já está aberto, oferece reiniciá-lo
    /// para o menu aparecer (ele volta sozinho na próxima vez que o usuário abrir uma pasta).
    /// </summary>
    private static void AskRestartNautilus()
    {
        if (System.Diagnostics.Process.GetProcessesByName("nautilus").Length == 0)
            return;
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            if (await LenoShot.Controls.ConfirmWindow.AskAsync("Menu do botão direito",
                    "Para o menu do LenoShot aparecer ao clicar com o botão direito em imagens, o Nautilus " +
                    "precisa ser reiniciado. As janelas de pastas abertas serão fechadas.",
                    "Reiniciar o Nautilus"))
                _ = SystemIntegration.Run("nautilus", ["-q"]);
        });
    }

    private static void WriteExecutable(string path, string content)
    {
        Write(path, content);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                       UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    /// <summary>Apaga se existir. (File.Delete aceita arquivo ausente, mas falha se a pasta não existe.)</summary>
    private static void DeleteFile(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    // ───────────── Windows ─────────────

    private const string ClassesRoot = @"Software\Classes\SystemFileAssociations";
    private const string MenuKey = "LenoShot";

    /// <summary>
    /// Extensões que algumas versões do Windows não marcam como "image" (PerceivedType): recebem o
    /// menu direto na extensão. As demais já são cobertas por SystemFileAssociations\image.
    /// </summary>
    private static readonly string[] ExtraExtensions = [".webp", ".avif", ".heic", ".heif", ".jfif", ".ico"];

    [SupportedOSPlatform("windows")]
    private static void ApplyWindows(bool enabled)
    {
        var targets = new List<string> { "image" };
        foreach (var ext in ExtraExtensions)
        {
            using var key = Registry.ClassesRoot.OpenSubKey(ext);
            var perceived = key?.GetValue("PerceivedType") as string;
            if (!string.Equals(perceived, "image", StringComparison.OrdinalIgnoreCase))
                targets.Add(ext);
            else
                Registry.CurrentUser.DeleteSubKeyTree($@"{ClassesRoot}\{ext}\shell\{MenuKey}", throwOnMissingSubKey: false);
        }

        if (!enabled || Environment.ProcessPath is not { } exe)
        {
            foreach (var target in targets.Concat(ExtraExtensions))
                Registry.CurrentUser.DeleteSubKeyTree($@"{ClassesRoot}\{target}\shell\{MenuKey}", throwOnMissingSubKey: false);
            if (Environment.ProcessPath is { } current)
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Applications\{Path.GetFileName(current)}", throwOnMissingSubKey: false);
            NotifyShellChanged();
            return;
        }

        foreach (var target in targets)
        {
            using var menu = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\{target}\shell\{MenuKey}");
            menu.SetValue("MUIVerb", "LenoShot");
            menu.SetValue("Icon", $"\"{exe}\",0");
            menu.SetValue("SubCommands", ""); // submenu com os itens de "shell" abaixo
            for (var i = 0; i < Actions.Length; i++)
            {
                var (key, label, command) = Actions[i];
                using var item = menu.CreateSubKey($@"shell\{i + 1:00}{key}");
                item.SetValue("MUIVerb", label);
                // Base64 só faz sentido para um arquivo: com vários selecionados, o item some
                if (command == "copy-base64")
                    item.SetValue("MultiSelectModel", "Single");
                using var cmd = item.CreateSubKey("command");
                cmd.SetValue("", $"\"{exe}\" {command} \"%1\"");
            }
        }

        // "Abrir com → LenoShot"
        using (var app = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Applications\{Path.GetFileName(exe)}"))
        {
            app.SetValue("FriendlyAppName", "LenoShot");
            using (var open = app.CreateSubKey(@"shell\open\command"))
                open.SetValue("", $"\"{exe}\" edit-image \"%1\"");
            using var types = app.CreateSubKey("SupportedTypes");
            foreach (var ext in ImageIO.InputExtensions)
                types.SetValue(ext, "");
        }

        NotifyShellChanged();
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>Avisa o Explorer que as associações mudaram (o menu novo aparece sem reiniciar).</summary>
    private static void NotifyShellChanged()
    {
        try { SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero); } catch { /* opcional */ }
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal partial class LenoShotJson : System.Text.Json.Serialization.JsonSerializerContext;
