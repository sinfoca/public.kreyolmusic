using System.Text.Json;
using System.Text.RegularExpressions;

namespace KreyolMusic.Core.Translation;

/// <summary>Reads a translation service's answer and refuses one that is incomplete or changed the page's structure.</summary>
public static partial class TranslationCheck
{
    /// <summary>Tags that must appear as often as in the original. Bold and the like may move with the wording.</summary>
    private static readonly string[] Structure =
        ["p", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "table", "tr", "td", "th", "a", "img", "iframe", "figure"];

    /// <summary>
    /// The translated fields; both null when the text was already in the target language. With <paramref name="ownLanguage"/>,
    /// the text was labelled with the target language: an answer that is nearly the same text is only a correction of the
    /// writer's own words, so it counts as already in that language.
    /// </summary>
    public static (IReadOnlyDictionary<string, string>? Fields, string? Problem) Read(IReadOnlyDictionary<string, string> source, string? answer,
        bool ownLanguage = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(answer ?? "");
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, "The answer was not in the expected form.");
            if (doc.RootElement.TryGetProperty("same_language", out var same) && same.ValueKind == JsonValueKind.True) return (null, null);
            if (!doc.RootElement.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
                return (null, "The answer has no translation.");

            var result = new Dictionary<string, string>();
            foreach (var (name, original) in source)
            {
                if (!fields.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
                    || value.GetString()!.Replace("\0", "").Trim() is not { Length: > 0 } text)
                    return (null, $"The {name} is missing from the answer.");
                if (name == "title" || name.StartsWith("answer", StringComparison.Ordinal)) text = Whitespace().Replace(text, " ");
                if (Compare(original, text) is { } problem) return (null, $"The {name}: {problem}");
                result[name] = text;
            }
            return ownLanguage && Similarity(string.Join('\n', source.Values), string.Join('\n', source.Keys.Select(k => result[k]))) >= 0.8
                ? (null, null) : (result, null);
        }
        catch (JsonException)
        {
            return (null, "The answer was not in the expected form.");
        }
    }

    /// <summary>From 0 to 1: how many pairs of neighbouring letters the texts share, without tags, links, spaces and punctuation.</summary>
    private static double Similarity(string a, string b)
    {
        static Dictionary<(char, char), int> Pairs(string text)
        {
            var letters = TagOrLink().Replace(text, " ").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToList();
            return letters.Zip(letters.Skip(1)).GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count());
        }
        var (x, y) = (Pairs(a), Pairs(b));
        var total = x.Values.Sum() + y.Values.Sum();
        return total == 0 ? 1 : 2.0 * x.Sum(p => Math.Min(p.Value, y.GetValueOrDefault(p.Key))) / total;
    }

    private static string? Compare(string original, string translated)
    {
        var (before, after) = (Tags(original), Tags(translated));
        if (after.Keys.Any(t => !before.ContainsKey(t))) return "the translation added HTML tags.";
        if (Structure.Any(t => before.GetValueOrDefault(t) != after.GetValueOrDefault(t))) return "the translation changed the HTML structure.";
        var links = Links(original);
        return Links(translated).IsSubsetOf(links) ? null : "the translation changed a link.";
    }

    private static Dictionary<string, int> Tags(string html) => OpeningTag().Matches(html)
        .GroupBy(m => m.Groups[1].Value.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());

    private static HashSet<string> Links(string html) => LinkAttribute().Matches(html)
        .Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim('"', '\''))).ToHashSet();

    [GeneratedRegex(@"<([a-zA-Z][a-zA-Z0-9]*)\b")] private static partial Regex OpeningTag();
    [GeneratedRegex("""\s(?:href|src)\s*=\s*("[^"]*"|'[^']*')""", RegexOptions.IgnoreCase)] private static partial Regex LinkAttribute();
    [GeneratedRegex(@"<[^>]*>|https?://[^\s<]+")] private static partial Regex TagOrLink();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}
