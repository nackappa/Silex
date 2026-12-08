using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using Notchify.App.Media;
using Notchify.App.Mvvm;
using Notchify.Core.Diagnostics;
using Notchify.Core.Formatting;
using Notchify.Core.Lyrics;
using Notchify.Core.Settings;

namespace Notchify.App.ViewModels;

public sealed class MediaViewModel : ObservableObject
{
    private readonly MediaSessionService _service;
    private readonly LyricsService? _lyricsService;
    private readonly AppSettings? _settings;
    private readonly Action? _saveSettings;
    private MediaSnapshot _snapshot = MediaSnapshot.Empty;
    private TrackLyrics _lyrics = TrackLyrics.None;
    private string? _lyricsTrackKey;
    private CancellationTokenSource? _lyricsCts;
    private LyricsState _lyricsState = LyricsState.Idle;
    private int _currentLyric = -1;
    private double _progress;
    private string _positionText = string.Empty;
    private string _durationText = string.Empty;

    public MediaViewModel(MediaSessionService service, LyricsService? lyrics = null, AppSettings? settings = null, Action? saveSettings = null)
    {
        _service = service;
        _lyricsService = lyrics;
        _settings = settings;
        _saveSettings = saveSettings;
        ToggleLyricsCommand = new RelayCommand(() => ShowLyrics = !ShowLyrics);
        RetryLyricsCommand = new RelayCommand(() => { _lyricsTrackKey = null; RefreshLyrics(); });
        _service.Changed += (_, s) => Apply(s);
        PlayPauseCommand = new RelayCommand(() => _ = _service.TogglePlayPauseAsync(), () => _snapshot.CanPlayPause);
        NextCommand = new RelayCommand(() => _ = _service.NextAsync(), () => _snapshot.CanNext);
        PreviousCommand = new RelayCommand(() => _ = _service.PreviousAsync(), () => _snapshot.CanPrevious);
    }

    public RelayCommand PlayPauseCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand ToggleLyricsCommand { get; }
    public RelayCommand RetryLyricsCommand { get; }

    public bool IsServiceAvailable => _service.IsAvailable;
    public bool HasMedia => _snapshot.HasSession;
    public bool HasNoMedia => !_snapshot.HasSession;

    /// <summary>The title, or the player's name when the source publishes no title.</summary>
    public string DisplayTitle => _snapshot.Title ?? (string.IsNullOrEmpty(_snapshot.SourceApp) ? string.Empty : _snapshot.SourceApp);
    public string? Artist => _snapshot.Artist;
    public bool HasArtist => _snapshot.Artist is not null;
    public string SourceApp => _snapshot.SourceApp;
    public bool HasSourceLine => _snapshot.Title is not null && !string.IsNullOrEmpty(_snapshot.SourceApp);
    public BitmapSource? Thumbnail => _snapshot.Thumbnail;
    public bool HasThumbnail => _snapshot.Thumbnail is not null;
    public bool IsPlaying => _snapshot.IsPlaying;
    public string PlayPauseGlyph => _snapshot.IsPlaying ? "" : "";
    public bool CanPlayPause => _snapshot.CanPlayPause;
    public bool CanNext => _snapshot.CanNext;
    public bool CanPrevious => _snapshot.CanPrevious;
    public bool CanSeek => _snapshot.CanSeek;
    public bool HasTimeline => _snapshot.Duration is not null;

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public string PositionText
    {
        get => _positionText;
        private set => Set(ref _positionText, value);
    }

    public string DurationText
    {
        get => _durationText;
        private set => Set(ref _durationText, value);
    }

    // ───────────────────────────── lyrics ─────────────────────────────

    public enum LyricsState { Idle, Loading, Synced, Plain, Instrumental, NotFound, Offline }

    /// <summary>Lyrics feature allowed in settings (shows the button).</summary>
    public bool LyricsAvailable => _lyricsService is not null && (_settings?.EnableLyrics ?? true);

    /// <summary>The lyrics view is open (persisted). Lyrics are only looked up while it is.</summary>
    public bool ShowLyrics
    {
        get => LyricsAvailable && (_settings?.ShowLyrics ?? false);
        set
        {
            if (_settings is null || _settings.ShowLyrics == value) return;
            _settings.ShowLyrics = value;
            _saveSettings?.Invoke();
            RaiseLyrics();
            RefreshLyrics();
        }
    }

    public bool ShowTrackDetails => !ShowLyrics;
    public LyricsState LyricsStatus => _lyricsState;
    public IReadOnlyList<LyricLine> LyricLines => _lyrics.Lines;
    public string? PlainLyrics => _lyrics.PlainText;
    public bool HasSyncedLyrics => ShowLyrics && _lyricsState == LyricsState.Synced;
    public bool HasPlainLyrics => ShowLyrics && _lyricsState == LyricsState.Plain;
    public bool HasLyricsMessage => ShowLyrics && _lyricsState is not (LyricsState.Synced or LyricsState.Plain);
    public bool CanRetryLyrics => _lyricsState == LyricsState.Offline;

    public string LyricsMessage => _lyricsState switch
    {
        LyricsState.Loading => "Buscando a letra…",
        LyricsState.Instrumental => "Instrumental ♪",
        LyricsState.NotFound => "Letra não encontrada para esta faixa.",
        LyricsState.Offline => "Não foi possível buscar a letra (sem conexão?).",
        _ => _snapshot.Title is null ? "Sem título para buscar a letra." : string.Empty,
    };

    /// <summary>Index of the line being sung now (-1 before the first line).</summary>
    public int CurrentLyricIndex
    {
        get => _currentLyric;
        private set => Set(ref _currentLyric, value);
    }

    /// <summary>Jumps playback to a lyric line (when the player allows seeking).</summary>
    public void SeekTo(TimeSpan time)
    {
        if (!_snapshot.CanSeek) return;
        _ = _service.SeekAsync(time);
    }

    public void ApplySettings()
    {
        RaiseLyrics();
        RefreshLyrics();
    }

    private void RaiseLyrics()
    {
        foreach (var name in new[]
                 {
                     nameof(LyricsAvailable), nameof(ShowLyrics), nameof(ShowTrackDetails), nameof(LyricsStatus), nameof(LyricLines),
                     nameof(PlainLyrics), nameof(HasSyncedLyrics), nameof(HasPlainLyrics), nameof(HasLyricsMessage), nameof(LyricsMessage),
                     nameof(CanRetryLyrics),
                 })
        {
            Raise(name);
        }
    }

    private void SetLyrics(LyricsState state, TrackLyrics lyrics)
    {
        _lyricsState = state;
        _lyrics = lyrics;
        CurrentLyricIndex = -1;
        RaiseLyrics();
        UpdateLyricIndex();
    }

    /// <summary>Looks up lyrics for the current track when the lyrics view is open.</summary>
    private void RefreshLyrics()
    {
        if (!ShowLyrics || _lyricsService is null || !_snapshot.HasSession) return;
        var key = _snapshot.TrackKey;
        if (key == _lyricsTrackKey) return;
        _lyricsTrackKey = key;
        _lyricsCts?.Cancel();

        if (_snapshot.Title is null)
        {
            SetLyrics(LyricsState.Idle, TrackLyrics.None);
            return;
        }

        var cts = _lyricsCts = new CancellationTokenSource();
        SetLyrics(LyricsState.Loading, TrackLyrics.None);
        var snap = _snapshot;
        _ = LoadAsync();

        async Task LoadAsync()
        {
            try
            {
                var lyrics = await _lyricsService.GetAsync(snap.Title, snap.Artist, snap.AlbumTitle, snap.Duration, cts.Token);
                if (cts.IsCancellationRequested) return;
                var state = lyrics.IsSynced ? LyricsState.Synced
                    : lyrics.PlainText is not null ? LyricsState.Plain
                    : lyrics.IsInstrumental ? LyricsState.Instrumental
                    : LyricsState.NotFound;
                SetLyrics(state, lyrics);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                Log.Warn("Lyrics lookup failed: " + ex.Message);
                if (!cts.IsCancellationRequested)
                {
                    _lyricsTrackKey = null; // allow retry
                    SetLyrics(LyricsState.Offline, TrackLyrics.None);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Unexpected lyrics error.", ex);
                if (!cts.IsCancellationRequested) SetLyrics(LyricsState.Offline, TrackLyrics.None);
            }
        }
    }

    private void UpdateLyricIndex()
    {
        if (_lyricsState != LyricsState.Synced) return;
        var position = _snapshot.EstimatePosition(DateTimeOffset.Now);
        // Show a line a hair early: it reads better than one that lags behind the voice.
        CurrentLyricIndex = position is null ? -1 : _lyrics.IndexAt(position.Value + TimeSpan.FromMilliseconds(250));
    }

    public void Seek(double fraction)
    {
        if (_snapshot.Duration is not TimeSpan duration || !_snapshot.CanSeek) return;
        _ = _service.SeekAsync(TimeSpan.FromTicks((long)(duration.Ticks * Math.Clamp(fraction, 0, 1))));
    }

    /// <summary>Advances the estimated position; call a few times per second while visible.</summary>
    public void UpdateTimeline()
    {
        var duration = _snapshot.Duration;
        var position = _snapshot.EstimatePosition(DateTimeOffset.Now);
        if (duration is null || position is null)
        {
            Progress = 0;
            PositionText = string.Empty;
            DurationText = string.Empty;
            return;
        }
        Progress = position.Value.TotalMilliseconds / Math.Max(1, duration.Value.TotalMilliseconds);
        PositionText = Format.Duration(position.Value);
        DurationText = Format.Duration(duration.Value);
        UpdateLyricIndex();
    }

    private void Apply(MediaSnapshot snapshot)
    {
        _snapshot = snapshot;
        foreach (var name in new[]
                 {
                     nameof(HasMedia), nameof(HasNoMedia), nameof(DisplayTitle), nameof(Artist), nameof(HasArtist),
                     nameof(SourceApp), nameof(HasSourceLine), nameof(Thumbnail), nameof(HasThumbnail), nameof(IsPlaying),
                     nameof(PlayPauseGlyph), nameof(CanPlayPause), nameof(CanNext), nameof(CanPrevious), nameof(CanSeek),
                     nameof(HasTimeline), nameof(IsServiceAvailable),
                 })
        {
            Raise(name);
        }
        PlayPauseCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
        PreviousCommand.RaiseCanExecuteChanged();
        RefreshLyrics();
        UpdateTimeline();
    }
}
