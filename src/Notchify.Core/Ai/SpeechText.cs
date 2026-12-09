using System.Text;
using System.Text.RegularExpressions;

namespace Notchify.Core.Ai;

/// <summary>Turns an on-screen answer into something pleasant to hear.</summary>
public static class SpeechText
{
    private static readonly Regex Markdown = new(@"(\*\*|__|\*|`+|^#{1,6}\s*|^\s*[-•·]\s+|^\s*\d+[.)]\s+)", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex Links = new(@"https?://\S+", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// Strips markdown, links and emoji, joins lines into sentences and keeps the first
    /// <paramref name="maxChars"/> characters, cut at a sentence end (long answers stay on screen).
    /// </summary>
    public static string ForSpeech(string text, int maxChars = 600)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var t = Markdown.Replace(RemoveEmoji(text), string.Empty);
        t = Links.Replace(t, "o link na tela");

        var sb = new StringBuilder(t.Length);
        foreach (var line in t.Split('\n'))
        {
            var l = line.Trim();
            if (l.Length == 0) continue;
            sb.Append(l);
            if (!".!?:;".Contains(l[^1])) sb.Append('.');
            sb.Append(' ');
        }
        t = Spaces.Replace(sb.ToString(), " ").Trim();

        if (t.Length <= maxChars) return t;
        var cut = t.LastIndexOfAny(new[] { '.', '!', '?' }, maxChars - 1);
        return cut > maxChars / 3 ? t[..(cut + 1)] : t[..maxChars].TrimEnd() + "…";
    }

    private static string RemoveEmoji(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsSurrogatePair(s, i)) { i++; continue; }              // most emoji
            if (s[i] is >= '☀' and <= '➿' or '️') continue;   // symbols, dingbats
            sb.Append(s[i]);
        }
        return sb.ToString();
    }
}
