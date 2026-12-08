namespace Notchify.Core.Media;

public static class MediaTimeline
{
    /// <summary>
    /// Estimates the current playback position. Windows reports the position together with
    /// the moment it was sampled; while playing, the real position has advanced since then.
    /// Returns null when the source does not expose a usable timeline (never invents one).
    /// </summary>
    public static TimeSpan? EstimatePosition(
        TimeSpan position,
        TimeSpan start,
        TimeSpan end,
        DateTimeOffset lastUpdated,
        DateTimeOffset now,
        bool isPlaying,
        double playbackRate = 1.0)
    {
        if (end <= start) return null;
        var current = position;
        if (isPlaying && lastUpdated > DateTimeOffset.MinValue && lastUpdated.Year > 1601)
        {
            var since = now - lastUpdated;
            if (since > TimeSpan.Zero && since < TimeSpan.FromHours(6))
                current += TimeSpan.FromTicks((long)(since.Ticks * (playbackRate <= 0 ? 1 : playbackRate)));
        }
        if (current < start) current = start;
        if (current > end) current = end;
        return current - start;
    }

    public static TimeSpan? Duration(TimeSpan start, TimeSpan end) => end > start ? end - start : null;
}

public static class MediaAppNames
{
    private static readonly (string Key, string Name)[] Known =
    {
        ("spotify", "Spotify"),
        ("chrome", "Google Chrome"),
        ("msedge", "Microsoft Edge"),
        ("firefox", "Firefox"),
        ("opera", "Opera"),
        ("brave", "Brave"),
        ("vivaldi", "Vivaldi"),
        ("zen", "Zen"),
        ("arc", "Arc"),
        ("zunemusic", "Media Player"),
        ("microsoft.media.player", "Media Player"),
        ("zunevideo", "Filmes e TV"),
        ("vlc", "VLC"),
        ("itunes", "iTunes"),
        ("applemusic", "Apple Music"),
        ("appletv", "Apple TV"),
        ("deezer", "Deezer"),
        ("tidal", "TIDAL"),
        ("amazonmusic", "Amazon Music"),
        ("youtubemusic", "YouTube Music"),
        ("foobar2000", "foobar2000"),
        ("musicbee", "MusicBee"),
        ("aimp", "AIMP"),
        ("discord", "Discord"),
    };

    /// <summary>Turns an AppUserModelId like "Spotify.exe" or "MSEdge" into a friendly name.</summary>
    public static string Friendly(string? appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId)) return string.Empty;
        var id = appUserModelId.ToLowerInvariant();
        foreach (var (key, name) in Known)
            if (id.Contains(key)) return name;

        // Fallback: strip path, package suffix and extension.
        var name2 = appUserModelId;
        var bang = name2.IndexOf('!');
        if (bang >= 0) name2 = name2[(bang + 1)..];
        name2 = Path.GetFileNameWithoutExtension(name2.Split('\\', '/').Last());
        var underscore = name2.IndexOf('_');
        if (underscore > 0) name2 = name2[..underscore];
        var dot = name2.LastIndexOf('.');
        if (dot >= 0 && dot < name2.Length - 1) name2 = name2[(dot + 1)..];
        return name2;
    }
}
