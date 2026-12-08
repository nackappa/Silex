using System.IO;
using System.Windows.Media.Imaging;
using Notchify.Core.Diagnostics;
using Notchify.Core.Media;
using Windows.Media.Control;
using WinMediaStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Notchify.App.Media;

/// <summary>Immutable snapshot of what is playing. Only contains data Windows actually reported.</summary>
public sealed record MediaSnapshot
{
    public static readonly MediaSnapshot Empty = new();

    public bool HasSession { get; init; }
    public string? Title { get; init; }
    public string? Artist { get; init; }
    public string? AlbumTitle { get; init; }
    public string SourceApp { get; init; } = string.Empty;
    public BitmapSource? Thumbnail { get; init; }
    public bool IsPlaying { get; init; }
    public bool CanPlayPause { get; init; }
    public bool CanNext { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanSeek { get; init; }

    // Raw timeline as reported by the source.
    public TimeSpan Position { get; init; }
    public TimeSpan StartTime { get; init; }
    public TimeSpan EndTime { get; init; }
    public DateTimeOffset LastUpdated { get; init; }
    public double PlaybackRate { get; init; } = 1;

    public TimeSpan? Duration => MediaTimeline.Duration(StartTime, EndTime);

    public TimeSpan? EstimatePosition(DateTimeOffset now) =>
        MediaTimeline.EstimatePosition(Position, StartTime, EndTime, LastUpdated, now, IsPlaying, PlaybackRate);

    public string TrackKey => $"{SourceApp}|{Title}|{Artist}";
}

/// <summary>
/// Reads Windows' Global System Media Transport Controls (the same source as the volume
/// flyout): Spotify, Chrome, Edge, Firefox, Media Player and any app that publishes a
/// media session. Also sends play/pause/next/previous/seek commands.
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private readonly System.Windows.Threading.Dispatcher _dispatcher;
    private readonly Dictionary<string, GlobalSystemMediaTransportControlsSession> _subscribed = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string? _thumbnailKey;
    private BitmapSource? _thumbnail;
    private bool _refreshQueued;
    private bool _wasPlaying;
    private string? _lastTrackKey;
    private bool _disposed;

    public MediaSessionService(System.Windows.Threading.Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public MediaSnapshot Current { get; private set; } = MediaSnapshot.Empty;
    public bool IsAvailable { get; private set; }

    /// <summary>Raised on the UI thread whenever the snapshot changes.</summary>
    public event EventHandler<MediaSnapshot>? Changed;
    /// <summary>Raised when playback starts (paused/stopped → playing).</summary>
    public event EventHandler? PlaybackStarted;
    /// <summary>Raised when a different track starts while playing.</summary>
    public event EventHandler? TrackChanged;

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => QueueRefresh();
            _manager.SessionsChanged += (_, _) => QueueRefresh();
            IsAvailable = true;
            QueueRefresh();
        }
        catch (Exception ex)
        {
            // e.g. Windows "N" editions without the Media Feature Pack.
            IsAvailable = false;
            Log.Error("Media sessions are unavailable.", ex);
        }
    }

    public Task TogglePlayPauseAsync() => RunCommand(s => s.TryTogglePlayPauseAsync().AsTask());
    public Task NextAsync() => RunCommand(s => s.TrySkipNextAsync().AsTask());
    public Task PreviousAsync() => RunCommand(s => s.TrySkipPreviousAsync().AsTask());

    public Task SeekAsync(TimeSpan positionFromStart)
    {
        var start = Current.StartTime;
        return RunCommand(s => s.TryChangePlaybackPositionAsync((start + positionFromStart).Ticks).AsTask());
    }

    private async Task RunCommand(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
    {
        var session = _session;
        if (session is null) return;
        try
        {
            await command(session);
        }
        catch (Exception ex)
        {
            Log.Warn("Media command failed.", ex);
        }
        QueueRefresh();
    }

    private void QueueRefresh()
    {
        if (_disposed) return;
        lock (_subscribed)
        {
            if (_refreshQueued) return;
            _refreshQueued = true;
        }
        // Coalesce bursts of WinRT events (they arrive on background threads).
        _ = _dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(60);
            lock (_subscribed) _refreshQueued = false;
            await RefreshAsync();
        });
    }

    private async Task RefreshAsync()
    {
        if (_manager is null || _disposed) return;
        try
        {
            var sessions = _manager.GetSessions();
            SyncSubscriptions(sessions);

            var current = _manager.GetCurrentSession();
            // Prefer whatever is actually playing; fall back to the system's "current" session.
            var playing = sessions.FirstOrDefault(s => SafeStatus(s) == WinMediaStatus.Playing);
            var chosen = (current is not null && SafeStatus(current) == WinMediaStatus.Playing) ? current : playing ?? current ?? sessions.FirstOrDefault();
            _session = chosen;

            if (chosen is null)
            {
                Publish(MediaSnapshot.Empty);
                return;
            }

            var props = await chosen.TryGetMediaPropertiesAsync();
            var playback = chosen.GetPlaybackInfo();
            var timeline = chosen.GetTimelineProperties();
            var controls = playback?.Controls;

            var title = NullIfEmpty(props?.Title);
            var artist = NullIfEmpty(props?.Artist) ?? NullIfEmpty(props?.AlbumArtist);
            var key = $"{chosen.SourceAppUserModelId}|{title}|{artist}";
            if (key != _thumbnailKey)
            {
                _thumbnailKey = key;
                _thumbnail = props?.Thumbnail is null ? null : await LoadThumbnailAsync(props.Thumbnail);
            }

            var snapshot = new MediaSnapshot
            {
                HasSession = true,
                Title = title,
                Artist = artist,
                AlbumTitle = NullIfEmpty(props?.AlbumTitle),
                SourceApp = MediaAppNames.Friendly(chosen.SourceAppUserModelId),
                Thumbnail = _thumbnail,
                IsPlaying = playback?.PlaybackStatus == WinMediaStatus.Playing,
                CanPlayPause = controls is not null && (controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled),
                CanNext = controls?.IsNextEnabled ?? false,
                CanPrevious = controls?.IsPreviousEnabled ?? false,
                CanSeek = controls?.IsPlaybackPositionEnabled ?? false,
                Position = timeline?.Position ?? TimeSpan.Zero,
                StartTime = timeline?.StartTime ?? TimeSpan.Zero,
                EndTime = timeline?.EndTime ?? TimeSpan.Zero,
                LastUpdated = timeline?.LastUpdatedTime ?? DateTimeOffset.MinValue,
                PlaybackRate = playback?.PlaybackRate ?? 1.0,
            };
            Publish(snapshot);
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to refresh media session.", ex);
        }
    }

    private void Publish(MediaSnapshot snapshot)
    {
        var startedPlaying = snapshot.IsPlaying && !_wasPlaying;
        var trackChanged = snapshot.IsPlaying && _wasPlaying && _lastTrackKey is not null && snapshot.TrackKey != _lastTrackKey;
        _wasPlaying = snapshot.IsPlaying;
        if (snapshot.HasSession) _lastTrackKey = snapshot.TrackKey;

        Current = snapshot;
        Changed?.Invoke(this, snapshot);
        if (startedPlaying) PlaybackStarted?.Invoke(this, EventArgs.Empty);
        else if (trackChanged) TrackChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncSubscriptions(IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        var alive = new HashSet<string>();
        foreach (var s in sessions)
        {
            var id = s.SourceAppUserModelId ?? string.Empty;
            alive.Add(id);
            if (_subscribed.ContainsKey(id)) continue;
            s.MediaPropertiesChanged += OnSessionChanged;
            s.PlaybackInfoChanged += OnSessionChanged;
            s.TimelinePropertiesChanged += OnSessionChanged;
            _subscribed[id] = s;
        }
        foreach (var id in _subscribed.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            var s = _subscribed[id];
            s.MediaPropertiesChanged -= OnSessionChanged;
            s.PlaybackInfoChanged -= OnSessionChanged;
            s.TimelinePropertiesChanged -= OnSessionChanged;
            _subscribed.Remove(id);
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) => QueueRefresh();

    private static WinMediaStatus? SafeStatus(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus; }
        catch { return null; }
    }

    private static async Task<BitmapSource?> LoadThumbnailAsync(Windows.Storage.Streams.IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            await using var source = ras.AsStreamForRead();
            var memory = new MemoryStream();
            await source.CopyToAsync(memory);
            if (memory.Length == 0) return null;
            memory.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 160;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not load media thumbnail.", ex);
            return null;
        }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public void Dispose()
    {
        _disposed = true;
        foreach (var s in _subscribed.Values)
        {
            try
            {
                s.MediaPropertiesChanged -= OnSessionChanged;
                s.PlaybackInfoChanged -= OnSessionChanged;
                s.TimelinePropertiesChanged -= OnSessionChanged;
            }
            catch { /* ignore */ }
        }
        _subscribed.Clear();
    }
}
