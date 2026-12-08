using Notchify.App.Interop;

namespace Notchify.App.Platform;

/// <summary>A physical display, in device pixels.</summary>
public sealed record MonitorInfo(string DeviceName, int Left, int Top, int Width, int Height, bool IsPrimary, int Index)
{
    public string DisplayName => IsPrimary ? $"Monitor {Index + 1} (principal) · {Width}×{Height}" : $"Monitor {Index + 1} · {Width}×{Height}";
}

public static class Monitors
{
    public static IReadOnlyList<MonitorInfo> All()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var list = new List<MonitorInfo>(screens.Length);
        // Order left-to-right so "Monitor 1" matches the physical layout.
        var ordered = screens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToArray();
        for (var i = 0; i < ordered.Length; i++)
        {
            var s = ordered[i];
            list.Add(new MonitorInfo(s.DeviceName, s.Bounds.Left, s.Bounds.Top, s.Bounds.Width, s.Bounds.Height, s.Primary, i));
        }
        return list;
    }

    public static MonitorInfo Resolve(string? deviceName)
    {
        var all = All();
        return all.FirstOrDefault(m => !string.IsNullOrEmpty(deviceName) && string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
               ?? all.FirstOrDefault(m => m.IsPrimary)
               ?? all[0];
    }

    /// <summary>Effective DPI scale of a monitor (1.0 = 96 DPI).</summary>
    public static double ScaleOf(MonitorInfo monitor)
    {
        try
        {
            var pt = new Native.POINT { X = monitor.Left + monitor.Width / 2, Y = monitor.Top + monitor.Height / 2 };
            var hmon = Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST);
            if (Native.GetDpiForMonitor(hmon, 0, out var dpiX, out _) == 0 && dpiX > 0)
                return dpiX / 96.0;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return 1.0;
    }
}
