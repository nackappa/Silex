using System.Globalization;
using System.Text;

namespace Silex.Core.Ai;

/// <summary>Result of checking a transcribed utterance for the wake word.</summary>
public readonly record struct WakeMatch(bool Matched, string Question)
{
    public static readonly WakeMatch None = new(false, string.Empty);
    public bool HasQuestion => Matched && Question.Length > 0;
}

/// <summary>
/// Detects the wake word ("Silex") at the start of what the speech recogniser heard and
/// splits off the question that follows. Speech-to-text spells an unusual word in many
/// ways ("Sílex", "Silex,", "Celex", "Si lex"), so the match is fuzzy but anchored to the
/// first few words, which keeps ordinary sentences from triggering it.
/// </summary>
public static class WakeWord
{
    public const string Default = "silex";

    /// <summary>Greetings people put before a name ("ei, Silex", "ô Silex").</summary>
    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal) { "ei", "hey", "oi", "o", "ola", "e", "ai", "hei", "eight", "eh" };

    /// <summary>
    /// How speech recognisers actually wrote "Silex" in our tests. None is a Portuguese word
    /// someone would start a sentence with, so they are safe to accept.
    /// </summary>
    private static readonly HashSet<string> KnownMishearings = new(StringComparer.Ordinal)
    {
        "cx", "clex", "aclex", "silate", "sirete", "silats", "sylex", "selex", "celex", "silete", "siriek", "sileks", "x" /* "Cs" */,
    };

    /// <summary>Real words one edit away from "silex" that must not wake the assistant.</summary>
    private static readonly HashSet<string> Blocked = new(StringComparer.Ordinal) { "sileo", "silas", "sileas", "simplex" };

    public static WakeMatch Match(string? transcript, string wakeWord = Default)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return WakeMatch.None;
        var target = Phonetic(Normalize(wakeWord).Replace(" ", string.Empty));
        var words = SplitWords(transcript);
        if (words.Count == 0) return WakeMatch.None;

        // Skip up to two leading fillers ("ei", "ô").
        var start = 0;
        // Also skip stray single letters the recogniser sometimes hears before a name ("H Celix").
        while (start < Math.Min(2, words.Count - 1) && (Fillers.Contains(Normalize(words[start])) || Normalize(words[start]).Length == 1)) start++;

        // The wake word may be heard as one word or split in two ("si lex").
        for (var take = 1; take <= 2 && start + take <= words.Count; take++)
        {
            var candidate = Phonetic(string.Concat(words.Skip(start).Take(take).Select(Normalize)));
            if (IsWakeWord(candidate, target))
            {
                var question = string.Join(' ', words.Skip(start + take)).Trim(' ', ',', '.', '!', '?', ':', ';', '-');
                return new WakeMatch(true, CapitalizeFirst(question));
            }
        }
        return WakeMatch.None;
    }

    /// <summary>
    /// When the keyword spotter heard "Silex" but the transcript spelled it beyond recognition
    /// ("H C X, qual é a capital…"), drop the garbled first part: everything up to the first
    /// comma/period within the first four words, otherwise just the first word.
    /// </summary>
    public static string QuestionAfterGarbledWake(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return string.Empty;
        var words = SplitWords(transcript);
        var cut = 1;
        for (var i = 0; i < Math.Min(4, words.Count); i++)
        {
            if (words[i].EndsWith(',') || words[i].EndsWith('.') || words[i].EndsWith('!'))
            {
                cut = i + 1;
                break;
            }
        }
        var question = string.Join(' ', words.Skip(cut)).Trim(' ', ',', '.', '!', '?', ':', ';', '-');
        return CapitalizeFirst(question);
    }

    private static bool IsWakeWord(string candidate, string target)
    {
        if (candidate.Length == 0 || Blocked.Contains(candidate)) return false;
        if (target == Phonetic(Default) && KnownMishearings.Contains(candidate)) return true;
        // One letter of tolerance ("celex", "silexi", "silec"); two for long wake words.
        var maxEdits = target.Length >= 7 ? 2 : 1;
        if (Math.Abs(candidate.Length - target.Length) <= maxEdits && Levenshtein(candidate, target) <= maxEdits) return true;
        // Same consonant skeleton ("selec", "select", "seelex" → s-l-x) on a short word: speech
        // recognisers mostly get the vowels of an unfamiliar name wrong, not its consonants.
        return candidate.Length <= target.Length + 3 && Skeleton(candidate) == Skeleton(target);
    }

    /// <summary>Consonants only, with the endings that sound like "x" folded to x ("ct", "cts", "c", "xs").</summary>
    public static string Skeleton(string word)
    {
        var w = word;
        foreach (var (from, to) in new[] { ("cts", "x"), ("ct", "x"), ("xs", "x"), ("ks", "x") }) w = w.Replace(from, to);
        if (w.EndsWith("ts")) w = w[..^2] + "x"; // "silets"
        if (w.EndsWith('c')) w = w[..^1] + "x";
        var sb = new StringBuilder(w.Length);
        foreach (var c in w)
        {
            if ("aeiou".Contains(c)) continue;
            if (sb.Length > 0 && sb[^1] == c) continue; // "ll" → "l"
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Folds spellings that sound alike in Portuguese, so "Celex", "Zilex" or "Silecs" compare
    /// as close to "silex": soft c → s, z → s, ss → s, y → i, ks/cs → x.
    /// </summary>
    public static string Phonetic(string word)
    {
        var sb = new StringBuilder(word.Length);
        for (var i = 0; i < word.Length; i++)
        {
            var c = word[i];
            var next = i + 1 < word.Length ? word[i + 1] : '\0';
            if (c == 'c' && next is 'e' or 'i') { sb.Append('s'); continue; }
            if ((c == 'c' || c == 'k') && next == 's') { sb.Append('x'); i++; continue; }
            if (c == 'z') { sb.Append('s'); continue; }
            if (c == 's' && next == 's') continue;
            if (c == 'y') { sb.Append('i'); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Lower-case, no accents, letters and digits only.</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (char.IsWhiteSpace(c)) sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    private static List<string> SplitWords(string text) =>
        text.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim())
            .Where(w => w.Trim(',', '.', '!', '?', ':', ';', '-', '"', '\'', '…').Length > 0)
            .ToList();

    private static string CapitalizeFirst(string s) =>
        s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.GetCultureInfo("pt-BR")) + s[1..];

    public static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
