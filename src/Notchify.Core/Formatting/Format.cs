using System.Globalization;

namespace Notchify.Core.Formatting;

public static class Format
{
    public static CultureInfo Culture { get; set; } = CultureInfo.CurrentCulture;

    /// <summary>"3:07", "1:02:03".</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>Timer display: "05:00" or "1:05:00".</summary>
    public static string Countdown(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        // Round up so "00:00" only shows when really finished.
        var seconds = (long)Math.Ceiling(t.TotalSeconds - 1e-9);
        var h = seconds / 3600;
        var m = seconds / 60 % 60;
        var s = seconds % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }

    /// <summary>Stopwatch display with hundredths: "01:23.45" or "1:01:23.45".</summary>
    public static string Stopwatch(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var hundredths = t.Milliseconds / 10;
        var sep = Culture.NumberFormat.NumberDecimalSeparator;
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}{sep}{hundredths:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}{sep}{hundredths:00}";
    }

    public static string Bytes(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        var i = 0;
        while (bytes >= 1024 && i < units.Length - 1)
        {
            bytes /= 1024;
            i++;
        }
        var format = i == 0 || bytes >= 100 ? "0" : "0.0";
        return bytes.ToString(format, Culture) + " " + units[i];
    }

    public static string Speed(double bytesPerSecond) => Bytes(Math.Max(0, bytesPerSecond)) + "/s";

    public static string Percent(double value) => Math.Round(Math.Clamp(value, 0, 100)).ToString("0", Culture) + "%";

    public static string Temperature(double? celsius) => celsius is double c ? Math.Round(c).ToString("0", Culture) + "°" : "—";

    /// <summary>"agora", "há 5 min", "ontem, 14:02", "12 de mar."</summary>
    public static string RelativeTime(DateTimeOffset when, DateTimeOffset now)
    {
        var diff = now - when;
        if (diff < TimeSpan.FromMinutes(1)) return "agora";
        if (diff < TimeSpan.FromHours(1)) return $"há {(int)diff.TotalMinutes} min";
        var localWhen = when.ToLocalTime();
        var localNow = now.ToLocalTime();
        if (localWhen.Date == localNow.Date) return "hoje, " + localWhen.ToString("HH:mm", Culture);
        if (localWhen.Date == localNow.Date.AddDays(-1)) return "ontem, " + localWhen.ToString("HH:mm", Culture);
        return localWhen.Year == localNow.Year
            ? localWhen.ToString("d 'de' MMM", Culture)
            : localWhen.ToString("d 'de' MMM 'de' yyyy", Culture);
    }
}
