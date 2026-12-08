using Notchify.App.Interop;

namespace Notchify.App.Platform;

/// <summary>
/// Detects games, videos and presentations running full screen so Notchify can step aside.
/// Combines the shell's own notification state with a geometry check of the foreground
/// window (catches borderless-windowed games that the shell does not flag).
/// </summary>
public static class FullscreenDetector
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland",
    };

    public static bool IsFullscreenActive(MonitorInfo monitor, IntPtr ownWindow)
    {
        try
        {
            var fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == ownWindow || fg == Native.GetShellWindow() || fg == Native.GetDesktopWindow())
                return false;
            if (ShellClasses.Contains(Native.GetClassName(fg)))
                return false;
            if (!Native.GetWindowRect(fg, out var rect)) return false;

            var coversMonitor = rect.Left <= monitor.Left && rect.Top <= monitor.Top
                                && rect.Right >= monitor.Left + monitor.Width
                                && rect.Bottom >= monitor.Top + monitor.Height;
            if (!coversMonitor) return false;

            // A maximised window with an auto-hidden taskbar also covers the monitor; that's not "full screen".
            if (Native.IsZoomed(fg))
            {
                return Native.SHQueryUserNotificationState(out var s) == 0 &&
                       s is Native.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                         or Native.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
