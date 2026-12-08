using Notchify.Core.Lyrics;

namespace Notchify.Tests;

public class LyricsTests
{
    private const string Sample = """
        [ar:Someone]
        [ti:Test]
        [00:01.50]primeira linha
        [00:04.00][00:20.25]refrão
        [00:08.120]terceira
        [00:12]
        """;

    [Fact]
    public void Lrc_parses_stamps_sorted_including_repeats_and_blank_lines()
    {
        var lines = LrcParser.Parse(Sample);
        Assert.Equal(5, lines.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lines[0].Time);
        Assert.Equal("primeira linha", lines[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(8120), lines[2].Time);
        Assert.Equal(string.Empty, lines[3].Text);                 // instrumental gap
        Assert.Equal(TimeSpan.FromMilliseconds(20250), lines[4].Time);
        Assert.Equal("refrão", lines[4].Text);
    }

    [Fact]
    public void Lrc_offset_shifts_lines_earlier()
    {
        var lines = LrcParser.Parse("[offset:+500]\n[00:02.00]a");
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lines[0].Time);
    }

    [Fact]
    public void Lrc_ignores_garbage()
    {
        Assert.Empty(LrcParser.Parse(null));
        Assert.Empty(LrcParser.Parse("no stamps here\n[ar:x]"));
    }

    [Theory]
    [InlineData(0.5, -1)]
    [InlineData(1.5, 0)]
    [InlineData(3.9, 0)]
    [InlineData(4.0, 1)]
    [InlineData(10, 2)]
    [InlineData(15, 3)]
    [InlineData(999, 4)]
    public void Current_line_follows_playback_position(double seconds, int expected)
    {
        var lyrics = new TrackLyrics(LrcParser.Parse(Sample), null, false);
        Assert.Equal(expected, lyrics.IndexAt(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData("Song Name (Official Video)", "Song Name")]
    [InlineData("Song Name [Lyric Video]", "Song Name")]
    [InlineData("Song Name - Remastered 2011", "Song Name")]
    [InlineData("Song Name (feat. Other)", "Song Name")]
    [InlineData("Song Name ft. Other", "Song Name")]
    [InlineData("Canção (Clipe Oficial)", "Canção")]
    [InlineData("Plain", "Plain")]
    public void Titles_are_cleaned_for_lookup(string raw, string expected) =>
        Assert.Equal(expected, LyricsQuery.CleanTitle(raw));

    [Fact]
    public void Video_titles_with_artist_dash_song_are_split()
    {
        var c = LyricsQuery.Candidates("The Band - Great Song (Official Music Video)", "TheBandVEVO");
        Assert.Contains(("The Band", "Great Song"), c);
    }

    [Fact]
    public void Spotify_style_metadata_is_used_directly()
    {
        var c = LyricsQuery.Candidates("Great Song - 2015 Remaster", "The Band, Guest");
        Assert.Equal(("The Band", "Great Song"), c[0]);
    }

    [Fact]
    public void No_title_means_no_lookup() => Assert.Empty(LyricsQuery.Candidates(null, "x"));

    [Fact]
    public void Lrclib_best_result_prefers_synced_and_matching_duration()
    {
        var json = """
            [
              {"trackName":"A","artistName":"B","duration":300,"instrumental":false,"plainLyrics":"far","syncedLyrics":"[00:01.00]far"},
              {"trackName":"A","artistName":"B","duration":181,"instrumental":false,"plainLyrics":"plain only","syncedLyrics":null},
              {"trackName":"A","artistName":"B","duration":183,"instrumental":false,"plainLyrics":"x","syncedLyrics":"[00:01.00]close"}
            ]
            """;
        var best = LrclibJson.Best(LrclibJson.ParseList(json), TimeSpan.FromSeconds(180));
        Assert.NotNull(best);
        var lyrics = LrclibJson.ToLyrics(best!);
        Assert.True(lyrics.IsSynced);
        Assert.Equal("close", lyrics.Lines[0].Text);
    }

    [Fact]
    public void Lrclib_bad_json_is_handled()
    {
        Assert.Null(LrclibJson.ParseEntry("not json"));
        Assert.Empty(LrclibJson.ParseList("{oops"));
    }
}
