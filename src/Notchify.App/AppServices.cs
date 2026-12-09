using System.Windows.Threading;
using Notchify.App.Audio;
using Notchify.App.Hardware;
using Notchify.App.Media;
using Notchify.App.ViewModels;
using Notchify.Core;
using Notchify.Core.Diagnostics;
using Notchify.Core.Notes;
using Notchify.Core.Settings;
using Notchify.Core.Timing;

namespace Notchify.App;

/// <summary>Binding root for the expanded panel.</summary>
public sealed class PanelContext
{
    public required ClockViewModel Clock { get; init; }
    public required MediaViewModel Media { get; init; }
    public required SystemViewModel System { get; init; }
    public required NotesViewModel Notes { get; init; }
    public required TimerViewModel Timer { get; init; }
    public required PowerViewModel Power { get; init; }
    public required VolumeViewModel Volume { get; init; }
    public required AiViewModel Ai { get; init; }
}

/// <summary>Composition root: creates and owns every service and view model.</summary>
public sealed class AppServices : IDisposable
{
    private readonly Mvvm.Debouncer _settingsSave = new(TimeSpan.FromMilliseconds(500));

    public AppServices(Dispatcher dispatcher)
    {
        Settings = new SettingsStore(AppPaths.SettingsFile);
        NotesStore = new NotesStore(AppPaths.NotesFile);
        try
        {
            NotesStore.Load();
        }
        catch (Exception ex)
        {
            Log.Error("Could not load notes.", ex);
        }

        Media = new MediaSessionService(dispatcher);
        Audio = new LoopbackAudioService();
        Lyrics = new LyricsService();
        VolumeControl = new VolumeService(dispatcher);
        LocalAi = new Ai.LocalAiService();
        SystemMonitor = new SystemMonitorService { Interval = TimeSpan.FromSeconds(Settings.Current.SystemRefreshSeconds) };

        var clockVm = new ClockViewModel();
        var systemVm = new SystemViewModel();
        SystemMonitor.Sampled += (_, snapshot) => dispatcher.BeginInvoke(() => systemVm.Apply(snapshot));

        Panel = new PanelContext
        {
            Clock = clockVm,
            Media = new MediaViewModel(Media, Lyrics, Settings.Current, () => _settingsSave.Run(SaveSettings)),
            System = systemVm,
            Notes = new NotesViewModel(NotesStore),
            Timer = new TimerViewModel(SystemClock.Instance, Settings.Current, () => _settingsSave.Run(SaveSettings)),
            Power = new PowerViewModel(SaveEverything),
            Volume = new VolumeViewModel(VolumeControl),
            Ai = new AiViewModel(LocalAi, dispatcher),
        };

        // Spoken questions go through the same chat as typed ones (on the UI thread).
        var ai = Panel.Ai;
        Voice = new Ai.VoiceAssistant((question, ct) => dispatcher.InvokeAsync(() => ai.AskAsync(question, ct)).Task.Unwrap());
        ai.Voice = Voice;
    }

    public SettingsStore Settings { get; }
    public NotesStore NotesStore { get; }
    public MediaSessionService Media { get; }
    public LoopbackAudioService Audio { get; }
    public LyricsService Lyrics { get; }
    public VolumeService VolumeControl { get; }
    public Ai.LocalAiService LocalAi { get; }
    public Ai.VoiceAssistant Voice { get; }
    public SystemMonitorService SystemMonitor { get; }
    public PanelContext Panel { get; }

    /// <summary>Persists notes and settings right now (before shutdown/restart).</summary>
    public void SaveEverything()
    {
        _settingsSave.Flush();
        Panel.Notes.OnPanelClosed();
        SaveSettings();
    }

    public void SaveSettings()
    {
        try
        {
            Settings.Save();
        }
        catch (Exception ex)
        {
            Log.Error("Could not save settings.", ex);
        }
    }

    public void Dispose()
    {
        _settingsSave.Flush();
        Panel.Notes.OnPanelClosed();
        SaveSettings();
        Audio.Dispose();
        Lyrics.Dispose();
        VolumeControl.Dispose();
        Voice.Dispose();
        LocalAi.Dispose();
        SystemMonitor.Dispose();
        Media.Dispose();
    }
}
