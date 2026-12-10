using Microsoft.Win32;
using Silex.Core.Diagnostics;

namespace Silex.App.Platform;

/// <summary>Start-with-Windows via the per-user Run key (no admin rights needed).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Silex";

    /// <summary>Replaces the "Notchify" Run entry of older versions with the "Silex" one.</summary>
    public static void MigrateFromLegacyName()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(Silex.Core.AppPaths.LegacyName) is null) return;
            key.DeleteValue(Silex.Core.AppPaths.LegacyName, throwOnMissingValue: false);
            Set(true);
            Log.Info("Start-with-Windows entry renamed from Notchify to Silex.");
        }
        catch (Exception ex)
        {
            Log.Warn("Could not migrate the start-with-Windows entry.", ex);
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read autostart state.", ex);
            return false;
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return;
                key.SetValue(ValueName, $"\"{exe}\" --autostart");
            }
            else if (key.GetValue(ValueName) is not null)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not change autostart state.", ex);
        }
    }
}
