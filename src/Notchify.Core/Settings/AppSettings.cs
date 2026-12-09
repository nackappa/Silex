using Notchify.Core.Mascot;
using Notchify.Core.Storage;

namespace Notchify.Core.Settings;

public enum ExpandMode
{
    Hover,
    Click,
}

/// <summary>All user preferences. Serialized to %APPDATA%\Notchify\settings.json.</summary>
public sealed class AppSettings
{
    public int Version { get; set; } = 1;

    // General
    public bool StartWithWindows { get; set; }
    /// <summary>Device name of the monitor (e.g. \\.\DISPLAY2). Null/empty = primary.</summary>
    public string? MonitorDeviceName { get; set; }
    public bool HideInFullscreen { get; set; } = true;

    // Appearance
    public double AnimationSpeed { get; set; } = 1.0;
    public double CapsuleOpacity { get; set; } = 0.97;

    // Expansion
    public ExpandMode ExpandMode { get; set; } = ExpandMode.Hover;
    public int HoverDelayMs { get; set; } = 220;
    public int CollapseDelayMs { get; set; } = 600;
    public bool PeekOnEvents { get; set; } = true;

    // Mascot
    public bool EyesFollowCursor { get; set; } = true;
    public BlinkFrequency BlinkFrequency { get; set; } = BlinkFrequency.Normal;
    public bool DanceToMusic { get; set; } = true;
    public bool ExpressionCurious { get; set; } = true;
    public bool ExpressionSurprised { get; set; } = true;
    public bool ExpressionSleepy { get; set; } = true;
    public bool ExpressionAttentive { get; set; } = true;
    public bool ExpressionHappy { get; set; } = true;
    public bool ExpressionRelaxed { get; set; } = true;
    public bool ExpressionHalfClosed { get; set; } = true;

    // Features
    public bool EnableMedia { get; set; } = true;
    public bool EnableVisualizer { get; set; } = true;
    /// <summary>Allow looking up lyrics online (LRCLIB) when the lyrics view is opened.</summary>
    public bool EnableLyrics { get; set; } = true;
    /// <summary>The media panel shows lyrics instead of track details (remembered).</summary>
    public bool ShowLyrics { get; set; }
    /// <summary>The capsule is tucked away at the top edge (right-click toggles).</summary>
    public bool Tucked { get; set; }
    /// <summary>Show the power button (shut down / restart) in the panel header.</summary>
    public bool EnablePowerButton { get; set; } = true;
    /// <summary>Volume slider in the media tab and mouse-wheel volume over the capsule.</summary>
    public bool EnableVolume { get; set; } = true;
    /// <summary>The "IA" tab: free AI that runs on this PC (model downloaded on first use).</summary>
    public bool EnableAi { get; set; } = true;
    /// <summary>Hands-free: listen for "Silex" and answer aloud. Off by default (uses the microphone).</summary>
    public bool EnableVoice { get; set; }
    /// <summary>Neural voice used to speak answers ("faber-medium", "cadu-medium", "jeff-medium").</summary>
    public string VoiceName { get; set; } = "faber-medium";
    public bool EnableSystemMonitor { get; set; } = true;
    public bool EnableNotes { get; set; } = true;
    public bool EnableTimer { get; set; } = true;

    // Details
    public double SystemRefreshSeconds { get; set; } = 1.5;
    public bool TimerSound { get; set; } = true;
    public bool TimerWindowsNotification { get; set; } = true;
    public int TimerLastMinutes { get; set; } = 5;
    public int TimerLastSeconds { get; set; }
    public string LastTab { get; set; } = "Media";

    /// <summary>Clamps every value into its valid range (protects against hand-edited files).</summary>
    public AppSettings Normalize()
    {
        AnimationSpeed = Math.Clamp(double.IsFinite(AnimationSpeed) ? AnimationSpeed : 1, 0.5, 2.0);
        CapsuleOpacity = Math.Clamp(double.IsFinite(CapsuleOpacity) ? CapsuleOpacity : 0.97, 0.55, 1.0);
        HoverDelayMs = Math.Clamp(HoverDelayMs, 0, 2000);
        CollapseDelayMs = Math.Clamp(CollapseDelayMs, 100, 5000);
        SystemRefreshSeconds = Math.Clamp(double.IsFinite(SystemRefreshSeconds) ? SystemRefreshSeconds : 1.5, 0.5, 10);
        TimerLastMinutes = Math.Clamp(TimerLastMinutes, 0, 999);
        TimerLastSeconds = Math.Clamp(TimerLastSeconds, 0, 59);
        if (!Enum.IsDefined(ExpandMode)) ExpandMode = ExpandMode.Hover;
        if (!Enum.IsDefined(BlinkFrequency)) BlinkFrequency = BlinkFrequency.Normal;
        LastTab ??= "Media";
        if (VoiceName is not ("faber-medium" or "cadu-medium" or "jeff-medium")) VoiceName = "faber-medium";
        return this;
    }

    public void ApplyTo(MascotSettings mascot)
    {
        mascot.FollowCursor = EyesFollowCursor;
        mascot.BlinkFrequency = BlinkFrequency;
        mascot.AnimationSpeed = AnimationSpeed;
        mascot.DanceToMusic = DanceToMusic;
        mascot.DisabledExpressions.Clear();
        if (!ExpressionCurious) mascot.DisabledExpressions.Add(Expression.Curious);
        if (!ExpressionSurprised) mascot.DisabledExpressions.Add(Expression.Surprised);
        if (!ExpressionSleepy) mascot.DisabledExpressions.Add(Expression.Sleepy);
        if (!ExpressionAttentive) mascot.DisabledExpressions.Add(Expression.Attentive);
        if (!ExpressionHappy) mascot.DisabledExpressions.Add(Expression.Happy);
        if (!ExpressionRelaxed) mascot.DisabledExpressions.Add(Expression.Relaxed);
        if (!ExpressionHalfClosed) mascot.DisabledExpressions.Add(Expression.HalfClosed);
    }
}

/// <summary>Owns the current settings instance and persists it.</summary>
public sealed class SettingsStore
{
    private readonly JsonFileStore<AppSettings> _file;

    public SettingsStore(string path)
    {
        _file = new JsonFileStore<AppSettings>(path);
        Current = _file.Load().Normalize();
    }

    public AppSettings Current { get; }

    public event EventHandler? Changed;

    public void Save()
    {
        Current.Normalize();
        _file.Save(Current);
    }

    /// <summary>Notifies listeners that settings changed (they re-apply), without saving.</summary>
    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
