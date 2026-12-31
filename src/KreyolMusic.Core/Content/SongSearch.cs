using System.Globalization;
using System.Text;

namespace KreyolMusic.Core.Content;

/// <summary>Forgiving search for people who don't know how a name is written: accents, capitals and word order don't
/// matter, the start of a word is enough, letters that sound alike count as the same, and a letter or two may be wrong.</summary>
public static class SongSearch
{
    /// <summary>"Kè m'  Kontan" → "ke m kontan".</summary>
    public static string Normalize(string? text)
    {
        var sb = new StringBuilder();
        foreach (var c in (text ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>How well a text matches; lower is better, null is no match. From <see cref="Guess"/> up the spelling differs.
    /// Both must be normalized.</summary>
    public static int? Score(string query, string text)
    {
        if (query.Length == 0 || text.Length == 0) return null;
        if (text == query) return 0;
        if (query.Length > 2 && text.Replace(" ", "").Contains(query.Replace(" ", ""), StringComparison.Ordinal)) return 1;
        var words = text.Split(' ');
        var total = 0;
        foreach (var q in query.Split(' '))
        {
            var best = words.Min(w => WordScore(q, w));
            if (best == int.MaxValue) return null;
            total += best;
        }
        return total;
    }

    public const int Guess = 1000;

    private static int WordScore(string q, string word)
    {
        if (word == q) return 1;
        if (word.StartsWith(q, StringComparison.Ordinal)) return 2;
        if (q.Length > 2 && word.Contains(q, StringComparison.Ordinal)) return 3;
        // Another spelling. Three letters are too few to be off by one, unless the first one is right ("jan", "jean").
        (q, word) = (Sound(q), Sound(word));
        // The start of a word written another way: "kl" while typing "kloue" for "Cloué".
        if (q.Length > 1 && word.StartsWith(q, StringComparison.Ordinal)) return Guess;
        var allowed = q.Length < 3 || (q.Length == 3 && word[0] != q[0]) ? 0 : q.Length < 7 ? 1 : 2;
        var wrong = Distance(q, word);
        // Against the start of the word too, while the fan is still typing it.
        if (q.Length > 3 && word.Length > q.Length) wrong = Math.Min(wrong, Distance(q, word[..q.Length]));
        return wrong <= allowed ? Guess * (wrong + 1) : int.MaxValue;
    }

    /// <summary>Letters that Kreyòl, French and English use for the same sound: "Coupé Cloué" and "koupe kloue".</summary>
    private static string Sound(string word)
    {
        var sb = new StringBuilder();
        foreach (var c in word.Replace("ph", "f").Replace("ou", "u").Replace("qu", "k"))
        {
            var s = c switch { 'c' or 'q' => 'k', 'y' => 'i', 'z' => 's', _ => c };
            if (sb.Length == 0 || sb[^1] != s) sb.Append(s);
        }
        return sb.ToString();
    }

    /// <summary>Letters to add, drop, change or swap with their neighbour to turn one word into the other.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var same = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + same);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
