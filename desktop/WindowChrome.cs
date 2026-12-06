using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

// Requests an immersive (dark) title bar from DWM. Silently does nothing on builds
// that predate the attribute, so the window keeps the standard frame.
internal static class WindowChrome
{
    private const int ImmersiveDarkMode = 20;
    private const int ImmersiveDarkModePre20H1 = 19;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void UseDarkTitleBar(Window window)
    {
        window.SourceInitialized += (sender, e) =>
        {
            try
            {
                IntPtr handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) return;
                int enabled = 1;
                if (DwmSetWindowAttribute(handle, ImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
                    DwmSetWindowAttribute(handle, ImmersiveDarkModePre20H1, ref enabled, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        };
    }
}
