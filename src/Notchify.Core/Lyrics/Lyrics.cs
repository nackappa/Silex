using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Notchify.Core.Lyrics;

/// <summary>One line of synced lyrics.</summary>
public readonly record struct LyricLine(TimeSpan Time, string Text);

/// <summary>Lyrics for a track: time-synced lines when available, otherwise plain text.</summary>
public sealed class TrackLyrics
{
    public static readonly TrackLyrics None = new(Array.Empty<LyricLine>(), null, false);

    public TrackLyrics(IReadOnlyList<LyricLine> lines, string? plainText, bool instrumental)
    {
        Lines = lines;
        PlainText = string.IsNullOrWhiteSpace(plainText) ? null : plainText.Trim();
        IsInstrumental = instrumental;
    }

    public IReadOnlyList<LyricLine> Lines { get; }
    public string? PlainText { get; }
    public bool IsInstrumental { get; }
    public bool IsSynced => Lines.Count > 0;
    public bool IsEmpty => !IsSynced && PlainText is null && !IsInstrumental;

    /// <summary>Index of the line being sung at <paramref name="position"/>; -1 before the first line.</summary>
    public int IndexAt(TimeSpan position)
    {
        if (Lines.Count == 0 || position < Lines[0].Time) return -1;
        int lo = 0, hi = Lines.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Lines[mid].Time <= position) lo = mid; else hi = mid - 1;
        }
        return lo;
    }
}

/// <summary>Parser for the LRC format ("[mm:ss.xx]text"), including multiple stamps per line and [offset:].</summary>
public static class LrcParser
{
    private static readonly Regex Stamp = new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly Regex Offset = new(@"^\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static IReadOnlyList<LyricLine> Parse(string? lrc)
    {
        if (string.IsNullOrWhiteSpace(lrc)) return Array.Empty<LyricLine>();
        var lines = new List<LyricLine>();
        var offsetMs = 0;
        foreach (var raw in lrc.Replace("\r", string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var off = Offset.Match(line);
            if (off.Success)
            {
                int.TryParse(off.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out offsetMs);
                continue;
            }

            var stamps = new List<TimeSpan>();
            var pos = 0;
            Match m;
            while ((m = Stamp.Match(line, pos)).Success && m.Index == pos)
            {
                var min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                var frac = m.Groups[3].Success ? m.Groups[3].Value : "0";
                var ms = int.Parse(frac.PadRight(3, '0')[..3], CultureInfo.InvariantCulture);
                stamps.Add(new TimeSpan(0, 0, min, sec, ms));
                pos = m.Index + m.Length;
            }
            if (stamps.Count == 0) continue; // metadata tags like [ar:] or plain text
            var text = line[pos..].Trim();
            foreach (var t in stamps) lines.Add(new LyricLine(t, text));
        }

        // A positive LRC offset means lyrics should appear earlier.
        var shift = TimeSpan.FromMilliseconds(-offsetMs);
        return lines
            .Select(l => l with { Time = l.Time + shift < TimeSpan.Zero ? TimeSpan.Zero : l.Time + shift })
            .OrderBy(l => l.Time)
            .ToList();
    }
}

/// <summary>Builds search terms from what media players publish (often noisy, e.g. YouTube titles).</summary>
public static class LyricsQuery
{
    private static readonly Regex Noise = new(
        @"\s*[\(\[][^\)\]]*(official|video|audio|lyric|letra|clipe|visualizer|live|ao vivo|remaster|hd|4k|mv|m/v)[^\)\]]*[\)\]]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DashSuffix = new(@"\s+-\s+(\d{4}\s+)?(remaster(ed)?|live|ao vivo|radio edit|single version|mono|stereo)\b.*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Feat = new(@"\s*[\(\[]?\s*(feat\.?|ft\.?|featuring|part\.?)\s+[^\)\]]*[\)\]]?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TopicSuffix = new(@"\s*-\s*Topic$|VEVO$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string CleanTitle(string title)
    {
        var t = Noise.Replace(title, string.Empty);
        t = DashSuffix.Replace(t, string.Empty);
        t = Feat.Replace(t, string.Empty);
        return Regex.Replace(t, @"\s{2,}", " ").Trim(' ', '-', '|', '"', '“', '”');
    }

    public static string CleanArtist(string artist)
    {
        var a = TopicSuffix.Replace(artist, string.Empty);
        a = Feat.Replace(a, string.Empty);
        // "Artist A, Artist B" / "A & B": the first one is enough for a lookup.
        var first = a.Split(new[] { ", ", " & ", " x ", " X ", "; " }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? a;
        return first.Trim();
    }

    /// <summary>Candidate (artist, title) pairs, best first.</summary>
    public static IReadOnlyList<(string Artist, string Title)> Candidates(string? title, string? artist)
    {
        var result = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(title)) return result;
        var cleanTitle = CleanTitle(title);
        var cleanArtist = string.IsNullOrWhiteSpace(artist) ? string.Empty : CleanArtist(artist);

        // Video titles are often "Artist - Song".
        var dash = cleanTitle.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            var left = cleanTitle[..dash].Trim();
            var right = CleanTitle(cleanTitle[(dash + 3)..]);
            if (left.Length > 0 && right.Length > 0)
            {
                if (cleanArtist.Length > 0 && left.Equals(cleanArtist, StringComparison.OrdinalIgnoreCase))
                    result.Add((cleanArtist, right));
                else
                {
                    if (cleanArtist.Length > 0) result.Add((cleanArtist, cleanTitle));
                    result.Add((CleanArtist(left), right));
                }
            }
        }
        if (cleanArtist.Length > 0) result.Add((cleanArtist, cleanTitle));
        return result.Distinct().ToList();
    }
}

/// <summary>Reads LRCLIB (lrclib.net) JSON responses.</summary>
public static class LrclibJson
{
    public sealed record Entry(string? TrackName, string? ArtistName, double? Duration, bool Instrumental, string? PlainLyrics, string? SyncedLyrics);

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static Entry? ParseEntry(string json)
    {
        try { return JsonSerializer.Deserialize<Entry>(json, Options); }
        catch (JsonException) { return null; }
    }

    public static IReadOnlyList<Entry> ParseList(string json)
    {
        try { return JsonSerializer.Deserialize<List<Entry>>(json, Options) ?? new List<Entry>(); }
        catch (JsonException) { return Array.Empty<Entry>(); }
    }

    /// <summary>Picks the best search result: synced lyrics first, then closest duration.</summary>
    public static Entry? Best(IEnumerable<Entry> entries, TimeSpan? duration)
    {
        return entries
            .Where(e => e.Instrumental || !string.IsNullOrWhiteSpace(e.SyncedLyrics) || !string.IsNullOrWhiteSpace(e.PlainLyrics))
            .Where(e => duration is null || e.Duration is null || Math.Abs(e.Duration.Value - duration.Value.TotalSeconds) <= 8)
            .OrderByDescending(e => !string.IsNullOrWhiteSpace(e.SyncedLyrics))
            .ThenBy(e => duration is null || e.Duration is null ? 0 : Math.Abs(e.Duration.Value - duration.Value.TotalSeconds))
            .FirstOrDefault();
    }

    public static TrackLyrics ToLyrics(Entry entry) =>
        new(LrcParser.Parse(entry.SyncedLyrics), entry.PlainLyrics, entry.Instrumental);
}
