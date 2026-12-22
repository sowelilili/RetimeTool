using System.Runtime.InteropServices;

namespace RetimeTool.App;

/// <summary>
/// Gives the window the icon of the program (packaging/icon.ico, which the build puts into the exe).
/// <para>
/// The taskbar takes its picture from the exe as soon as the Start menu or the taskbar itself holds
/// a shortcut to it, and from the window otherwise, so both have to carry the icon. GLFW would only
/// take one picture of 32 pixels for the taskbar, which draws 24 and shrinks it; Windows is asked
/// here for the size that is drawn, out of those in the file.
/// </para>
/// </summary>
internal static class WindowIcons
{
    /// <summary>The number the compiler gives to an application's own icon.</summary>
    private const int ApplicationIcon = 32512;

    private const uint ImageIcon = 1;
    private const int SetIcon = 0x0080;
    private const int Small = 0;
    private const int Big = 1;

    /// <summary>In pixels at 100 %: the title bar draws 16, the taskbar 24.</summary>
    private const int TitleBarSize = 16;
    private const int TaskbarSize = 24;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? name);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint LoadImageW(nint module, nint name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, int message, nint which, nint icon);

    /// <summary>The icons live as long as the window, which is as long as the process. Without one the window keeps Windows' own.</summary>
    public static void Apply(nint window)
    {
        try
        {
            int dpi = Math.Max(96, (int)GetDpiForWindow(window));
            Set(window, Small, TitleBarSize * dpi / 96);
            Set(window, Big, TaskbarSize * dpi / 96);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // A plain icon is not a reason to fail to open a window.
        }
    }

    private static void Set(nint window, int which, int size)
    {
        nint icon = LoadImageW(GetModuleHandleW(null), ApplicationIcon, ImageIcon, size, size, 0);
        if (icon != 0) SendMessageW(window, SetIcon, which, icon);
    }
}
