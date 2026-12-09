using System.Collections.ObjectModel;
using System.Diagnostics;
using Notchify.App.Mvvm;
using Notchify.App.Platform;
using Notchify.Core;
using Notchify.Core.Mascot;
using Notchify.Core.Settings;

namespace Notchify.App.ViewModels;

public sealed class MonitorOption : ObservableObject
{
    private readonly SettingsViewModel _owner;

    public MonitorOption(SettingsViewModel owner, MonitorInfo info)
    {
        _owner = owner;
        Info = info;
    }

    public MonitorInfo Info { get; }
    public string DisplayName => Info.DisplayName;

    public bool IsSelected
    {
        get => _owner.IsMonitorSelected(Info);
        set
        {
            if (value) _owner.SelectMonitor(Info);
        }
    }

    public void Refresh() => Raise(nameof(IsSelected));
}

/// <summary>Two-way bridge between the settings window and <see cref="AppSettings"/>. Every change is applied live and saved.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly Debouncer _saveDebouncer = new(TimeSpan.FromMilliseconds(400));

    private readonly Notchify.App.Ai.VoiceAssistant? _voice;

    public SettingsViewModel(SettingsStore store, Notchify.App.Ai.VoiceAssistant? voice = null)
    {
        _store = store;
        _voice = voice;
        TestVoiceCommand = new RelayCommand(async () =>
        {
            if (_voice is null) return;
            try { await _voice.SpeakAsync("Oi! Eu sou o Silex. É só me chamar e fazer a sua pergunta."); }
            catch (Exception ex) { Notchify.Core.Diagnostics.Log.Warn("Voice test failed.", ex); }
        });
        if (_voice is not null)
            _voice.StateChanged += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Raise(nameof(VoiceStatus)));
        S.StartWithWindows = AutoStart.IsEnabled() || S.StartWithWindows;
        RefreshMonitors();
        OpenDataFolderCommand = new RelayCommand(() =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDirectory}\"") { UseShellExecute = true }); }
            catch { /* ignore */ }
        });
        ResetCommand = new RelayCommand(ResetDefaults);
    }

    private AppSettings S => _store.Current;

    public ObservableCollection<MonitorOption> MonitorOptions { get; } = new();
    public RelayCommand OpenDataFolderCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand TestVoiceCommand { get; }

    public bool EnableVoice { get => S.EnableVoice; set { S.EnableVoice = value; Changed(); Raise(nameof(VoiceStatus)); } }
    public bool VoiceFaber { get => S.VoiceName == "faber-medium"; set { if (value) SetVoice("faber-medium"); } }
    public bool VoiceCadu { get => S.VoiceName == "cadu-medium"; set { if (value) SetVoice("cadu-medium"); } }
    public bool VoiceJeff { get => S.VoiceName == "jeff-medium"; set { if (value) SetVoice("jeff-medium"); } }

    private void SetVoice(string name)
    {
        if (S.VoiceName == name) return;
        S.VoiceName = name;
        Changed();
        Raise(nameof(VoiceFaber));
        Raise(nameof(VoiceCadu));
        Raise(nameof(VoiceJeff));
    }

    /// <summary>One line telling what the voice assistant is doing right now.</summary>
    public string VoiceStatus => _voice is null || !S.EnableVoice ? "Desligado." : _voice.State switch
    {
        Notchify.App.Ai.VoiceState.Preparing => $"Baixando os arquivos de voz (só na primeira vez)… {Math.Round(_voice.DownloadFraction * 100)}%",
        Notchify.App.Ai.VoiceState.Listening => "Ouvindo. Diga \"Silex\" e a sua pergunta.",
        Notchify.App.Ai.VoiceState.Awake => "Pode falar…",
        Notchify.App.Ai.VoiceState.Thinking => "Pensando…",
        Notchify.App.Ai.VoiceState.Speaking => "Respondendo…",
        Notchify.App.Ai.VoiceState.Failed => _voice.Error ?? "Não foi possível iniciar a voz.",
        _ => "Iniciando…",
    };
    public string Version => typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    public string DataFolder => AppPaths.DataDirectory;

    public bool StartWithWindows
    {
        get => S.StartWithWindows;
        set { S.StartWithWindows = value; AutoStart.Set(value); Changed(); }
    }

    public bool HideInFullscreen { get => S.HideInFullscreen; set { S.HideInFullscreen = value; Changed(); } }
    public double AnimationSpeed { get => S.AnimationSpeed; set { S.AnimationSpeed = value; Changed(); } }
    public double CapsuleOpacity { get => S.CapsuleOpacity; set { S.CapsuleOpacity = value; Changed(); } }

    public bool ExpandOnHover
    {
        get => S.ExpandMode == ExpandMode.Hover;
        set { if (value) { S.ExpandMode = ExpandMode.Hover; Changed(); Raise(nameof(ExpandOnClick)); } }
    }

    public bool ExpandOnClick
    {
        get => S.ExpandMode == ExpandMode.Click;
        set { if (value) { S.ExpandMode = ExpandMode.Click; Changed(); Raise(nameof(ExpandOnHover)); } }
    }

    public double HoverDelayMs { get => S.HoverDelayMs; set { S.HoverDelayMs = (int)Math.Round(value); Changed(); } }
    public double CollapseDelayMs { get => S.CollapseDelayMs; set { S.CollapseDelayMs = (int)Math.Round(value); Changed(); } }
    public bool PeekOnEvents { get => S.PeekOnEvents; set { S.PeekOnEvents = value; Changed(); } }

    public bool EyesFollowCursor { get => S.EyesFollowCursor; set { S.EyesFollowCursor = value; Changed(); } }
    public bool DanceToMusic { get => S.DanceToMusic; set { S.DanceToMusic = value; Changed(); } }

    public bool BlinkOff { get => S.BlinkFrequency == BlinkFrequency.Off; set => SetBlink(BlinkFrequency.Off, value); }
    public bool BlinkLow { get => S.BlinkFrequency == BlinkFrequency.Low; set => SetBlink(BlinkFrequency.Low, value); }
    public bool BlinkNormal { get => S.BlinkFrequency == BlinkFrequency.Normal; set => SetBlink(BlinkFrequency.Normal, value); }
    public bool BlinkHigh { get => S.BlinkFrequency == BlinkFrequency.High; set => SetBlink(BlinkFrequency.High, value); }

    public bool ExpressionCurious { get => S.ExpressionCurious; set { S.ExpressionCurious = value; Changed(); } }
    public bool ExpressionSurprised { get => S.ExpressionSurprised; set { S.ExpressionSurprised = value; Changed(); } }
    public bool ExpressionSleepy { get => S.ExpressionSleepy; set { S.ExpressionSleepy = value; Changed(); } }
    public bool ExpressionAttentive { get => S.ExpressionAttentive; set { S.ExpressionAttentive = value; Changed(); } }
    public bool ExpressionHappy { get => S.ExpressionHappy; set { S.ExpressionHappy = value; Changed(); } }
    public bool ExpressionRelaxed { get => S.ExpressionRelaxed; set { S.ExpressionRelaxed = value; Changed(); } }
    public bool ExpressionHalfClosed { get => S.ExpressionHalfClosed; set { S.ExpressionHalfClosed = value; Changed(); } }

    public bool EnableMedia { get => S.EnableMedia; set { S.EnableMedia = value; Changed(); } }
    public bool EnableVisualizer { get => S.EnableVisualizer; set { S.EnableVisualizer = value; Changed(); } }
    public bool EnableLyrics { get => S.EnableLyrics; set { S.EnableLyrics = value; Changed(); } }
    public bool EnableSystemMonitor { get => S.EnableSystemMonitor; set { S.EnableSystemMonitor = value; Changed(); } }
    public bool EnableNotes { get => S.EnableNotes; set { S.EnableNotes = value; Changed(); } }
    public bool EnableTimer { get => S.EnableTimer; set { S.EnableTimer = value; Changed(); } }
    public bool EnablePowerButton { get => S.EnablePowerButton; set { S.EnablePowerButton = value; Changed(); } }
    public bool EnableVolume { get => S.EnableVolume; set { S.EnableVolume = value; Changed(); } }
    public bool EnableAi { get => S.EnableAi; set { S.EnableAi = value; Changed(); } }

    public double SystemRefreshSeconds { get => S.SystemRefreshSeconds; set { S.SystemRefreshSeconds = Math.Round(value * 2) / 2; Changed(); } }
    public bool TimerSound { get => S.TimerSound; set { S.TimerSound = value; Changed(); } }
    public bool TimerWindowsNotification { get => S.TimerWindowsNotification; set { S.TimerWindowsNotification = value; Changed(); } }

    public bool IsMonitorSelected(MonitorInfo info)
    {
        var resolved = Monitors.Resolve(S.MonitorDeviceName);
        return string.Equals(resolved.DeviceName, info.DeviceName, StringComparison.OrdinalIgnoreCase);
    }

    public void SelectMonitor(MonitorInfo info)
    {
        S.MonitorDeviceName = info.IsPrimary ? null : info.DeviceName;
        foreach (var m in MonitorOptions) m.Refresh();
        Changed();
    }

    public void RefreshMonitors()
    {
        MonitorOptions.Clear();
        foreach (var m in Monitors.All()) MonitorOptions.Add(new MonitorOption(this, m));
    }

    public void Flush() => _saveDebouncer.Flush();

    private void SetBlink(BlinkFrequency value, bool selected)
    {
        if (!selected) return;
        S.BlinkFrequency = value;
        Changed();
        Raise(nameof(BlinkOff));
        Raise(nameof(BlinkLow));
        Raise(nameof(BlinkNormal));
        Raise(nameof(BlinkHigh));
    }

    private void ResetDefaults()
    {
        var defaults = new AppSettings();
        foreach (var prop in typeof(AppSettings).GetProperties().Where(p => p.CanWrite && p.CanRead))
        {
            if (prop.Name is nameof(AppSettings.StartWithWindows) or nameof(AppSettings.TimerLastMinutes)
                or nameof(AppSettings.TimerLastSeconds) or nameof(AppSettings.LastTab)) continue;
            prop.SetValue(S, prop.GetValue(defaults));
        }
        Changed();
        Raise(string.Empty); // refresh every binding
        foreach (var m in MonitorOptions) m.Refresh();
    }

    private void Changed()
    {
        _store.Current.Normalize();
        _store.NotifyChanged();
        _saveDebouncer.Run(_store.Save);
    }
}
