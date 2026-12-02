using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;

namespace LenoShot.Capture;

/// <summary>
/// Posicionamento de janelas em pixels exatos no Windows. Diferente do GNOME, o Windows respeita
/// a posição pedida; isto só garante o tamanho exato em pixels (sem arredondar pela escala).
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class Win32Window
{
    private static readonly nint HwndTopmost = -1;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint WmWindowPosChanging = 0x0046;

    public static void MoveResize(nint window, PixelRect rect) =>
        SetWindowPos(window, 0, rect.X, rect.Y, rect.Width, rect.Height, SwpNoZOrder | SwpNoOwnerZOrder | SwpNoActivate);

    /// <summary>Cobre o monitor inteiro, acima de tudo (inclusive da barra de tarefas).</summary>
    public static void MakeFullscreenOn(nint window, PixelRect monitor) =>
        SetWindowPos(window, HwndTopmost, monitor.X, monitor.Y, monitor.Width, monitor.Height, SwpNoOwnerZOrder);

    public static void FocusInput(nint window)
    {
        SetWindowPos(window, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        SetForegroundWindow(window);
    }

    /// <summary>Reafirma as janelas como "sempre por cima", sem ativá-las (a última fica por cima).</summary>
    public static void RaiseToTop(IReadOnlyList<nint> windows)
    {
        foreach (var window in windows)
            SetWindowPos(window, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
    }

    /// <summary>
    /// Gancho do WndProc (Win32Properties.AddWndProcHookCallback) que tira o tamanho mínimo da janela.
    /// O tratamento padrão de WM_WINDOWPOSCHANGING (DefWindowProc) não deixa uma janela de topo do
    /// Avalonia (overlapped, com WS_MINIMIZEBOX) ficar menor que 32×39 px, mesmo com WM_GETMINMAXINFO
    /// pedindo menos: uma faixa de 2 px da moldura voltava com 39 px. Tratando a mensagem aqui, o
    /// tamanho pedido é aplicado como está. Só serve para janelas sem borda posicionadas pelo app
    /// (sem maximizar nem redimensionar pelo usuário), que não dependem desse ajuste.
    /// </summary>
    public static nint KeepRequestedSize(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmWindowPosChanging)
            handled = true;
        return 0;
    }

    public static PixelRect? GetRect(nint window) =>
        GetWindowRect(window, out var r) ? new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : null;

    /// <summary>Recorta a janela em círculo ou retângulo arredondado.</summary>
    public static void SetShape(nint window, int width, int height, bool circle, int radius)
    {
        var region = circle ? CreateEllipticRgn(0, 0, width + 1, height + 1)
            : CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        SetWindowRgn(window, region, true); // o sistema passa a ser dono da região
    }

    [LibraryImport("gdi32.dll")] private static partial nint CreateEllipticRgn(int l, int t, int r, int b);
    [LibraryImport("gdi32.dll")] private static partial nint CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [LibraryImport("user32.dll")] private static partial int SetWindowRgn(nint hwnd, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hwnd, out Rect rect);
}
