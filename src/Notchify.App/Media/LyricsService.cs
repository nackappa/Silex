using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Notchify.Core;
using Notchify.Core.Diagnostics;
using Notchify.Core.Lyrics;

namespace Notchify.App.Media;

/// <summary>
/// Fetches lyrics from LRCLIB (https://lrclib.net), a free, open lyrics database with
/// time-synced lyrics and no API key. Only the track title, artist, album and duration are
/// sent, and only when the user opens the lyrics view. Results (including "not found") are
/// cached on disk so a track is looked up once.
/// </summary>
public sealed class LyricsService : IDisposable
{
    private static readonly TimeSpan NotFoundRetryAfter = TimeSpan.FromDays(1);

    private readonly HttpClient _http;
    private readonly string _cacheDir;
    private readonly Dictionary<string, TrackLyrics> _memory = new();

    public LyricsService()
    {
        _http = new HttpClient { BaseAddress = new Uri("https://lrclib.net/"), Timeout = TimeSpan.FromSeconds(10) };
        // LRCLIB asks clients to identify themselves; no personal data here.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Notchify/1.0 (Windows desktop lyrics viewer)");
        _cacheDir = Path.Combine(AppPaths.DataDirectory, "lyrics-cache");
    }

    /// <returns><see cref="TrackLyrics.None"/> when no lyrics exist; throws on network failure.</returns>
    public async Task<TrackLyrics> GetAsync(string? title, string? artist, string? album, TimeSpan? duration, CancellationToken ct)
    {
        var candidates = LyricsQuery.Candidates(title, artist);
        if (candidates.Count == 0) return TrackLyrics.None;

        var key = CacheKey(title, artist, duration);
        if (_memory.TryGetValue(key, out var cached)) return cached;
        if (TryReadDisk(key, out var fromDisk))
        {
            _memory[key] = fromDisk;
            return fromDisk;
        }

        TrackLyrics result = TrackLyrics.None;
        foreach (var (candArtist, candTitle) in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var entry = await GetExactAsync(candArtist, candTitle, album, duration, ct)
                        ?? await SearchAsync(candArtist, candTitle, duration, ct);
            if (entry is null) continue;
            result = LrclibJson.ToLyrics(entry);
            if (!result.IsEmpty) break;
        }

        _memory[key] = result;
        WriteDisk(key, result);
        return result;
    }

    private async Task<LrclibJson.Entry?> GetExactAsync(string artist, string title, string? album, TimeSpan? duration, CancellationToken ct)
    {
        if (duration is null) return null;
        var url = $"api/get?artist_name={Uri.EscapeDataString(artist)}&track_name={Uri.EscapeDataString(title)}"
                  + (string.IsNullOrWhiteSpace(album) ? string.Empty : $"&album_name={Uri.EscapeDataString(album)}")
                  + $"&duration={(int)Math.Round(duration.Value.TotalSeconds)}";
        using var response = await _http.GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var entry = LrclibJson.ParseEntry(await response.Content.ReadAsStringAsync(ct));
        return entry is not null && LrclibJson.Best(new[] { entry }, duration) is not null ? entry : null;
    }

    private async Task<LrclibJson.Entry?> SearchAsync(string artist, string title, TimeSpan? duration, CancellationToken ct)
    {
        var url = $"api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
        using var response = await _http.GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return LrclibJson.Best(LrclibJson.ParseList(await response.Content.ReadAsStringAsync(ct)), duration);
    }

    // ───────────────────────────── disk cache ─────────────────────────────

    private sealed record CacheFile(DateTimeOffset Saved, bool Found, string? Synced, string? Plain, bool Instrumental);

    private static string CacheKey(string? title, string? artist, TimeSpan? duration)
    {
        var raw = $"{title}|{artist}|{(duration is null ? "" : ((int)duration.Value.TotalSeconds).ToString())}".ToLowerInvariant();
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private bool TryReadDisk(string key, out TrackLyrics lyrics)
    {
        lyrics = TrackLyrics.None;
        try
        {
            var path = Path.Combine(_cacheDir, key + ".json");
            if (!File.Exists(path)) return false;
            var file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path));
            if (file is null) return false;
            if (!file.Found)
                return DateTimeOffset.Now - file.Saved < NotFoundRetryAfter; // remembered "not found" for a while
            lyrics = new TrackLyrics(LrcParser.Parse(file.Synced), file.Plain, file.Instrumental);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Lyrics cache read failed.", ex);
            return false;
        }
    }

    private void WriteDisk(string key, TrackLyrics lyrics)
    {
        try
        {
            Directory.CreateDirectory(_cacheDir);
            var synced = lyrics.IsSynced
                ? string.Join('\n', lyrics.Lines.Select(l => $"[{(int)l.Time.TotalMinutes:00}:{l.Time.Seconds:00}.{l.Time.Milliseconds / 10:00}]{l.Text}"))
                : null;
            var file = new CacheFile(DateTimeOffset.Now, !lyrics.IsEmpty, synced, lyrics.PlainText, lyrics.IsInstrumental);
            File.WriteAllText(Path.Combine(_cacheDir, key + ".json"), JsonSerializer.Serialize(file));
        }
        catch (Exception ex)
        {
            Log.Warn("Lyrics cache write failed.", ex);
        }
    }

    public void Dispose() => _http.Dispose();
}
