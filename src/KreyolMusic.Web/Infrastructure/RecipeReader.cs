using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>What a recipe article says about its dish. Only what is written there: a missing yield or time stays null.</summary>
public sealed record Recipe(IReadOnlyList<string> Ingredients, IReadOnlyList<string> Steps, string? Yield,
    TimeSpan? PrepTime, TimeSpan? CookTime);

/// <summary>Finds the recipe in an article's HTML: a heading "Ingredients" over a list and a heading "Preparation" over a
/// numbered list, in any of the site's languages.</summary>
public static partial class RecipeReader
{
    /// <summary>Null when the article isn't written as a recipe.</summary>
    public static Recipe? Read(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var body = new HtmlParser().ParseDocument(html).Body!;
        var headings = body.QuerySelectorAll("h1, h2, h3, h4, h5, h6");
        var ingredientsAt = headings.FirstOrDefault(h => IngredientHeading().IsMatch(Text(h)));
        if (ingredientsAt is null) return null;
        var ingredients = ItemsUnder(ingredientsAt, "ul, ol");
        var steps = headings.Where(h => StepHeading().IsMatch(Text(h))).Select(h => ItemsUnder(h, "ol"))
            .FirstOrDefault(s => s.Count > 0) ?? [];
        if (ingredients.Count == 0 || steps.Count == 0) return null;

        // The yield and the times stand in the introduction, before the ingredients.
        var facts = body.QuerySelectorAll("p")
            .Where(p => p.CompareDocumentPosition(ingredientsAt).HasFlag(DocumentPositions.Following))
            .Select(Text).Where(t => YieldLabel().IsMatch(t)).SelectMany(t => Separators().Split(t)).ToList();
        var yield = facts.Select(f => YieldLabel().Match(f) is { Success: true } m ? f[m.Length..].Trim() : null)
            .FirstOrDefault(y => y is not null && y.Any(char.IsAsciiDigit) && !Durations().IsMatch(y));
        var prep = facts.Where(f => PrepWord().IsMatch(f)).Select(Time).FirstOrDefault(t => t is not null);
        var cook = facts.Where(f => CookWord().IsMatch(f)).Select(Time).FirstOrDefault(t => t is not null);
        // Google wants the two together: one alone would look like the whole time.
        return prep is null || cook is null
            ? new Recipe(ingredients, steps, yield, null, null)
            : new Recipe(ingredients, steps, yield, prep, cook);
    }

    /// <summary>The items of the lists between a heading and the next one.</summary>
    private static List<string> ItemsUnder(IElement heading, string lists)
    {
        var items = new List<string>();
        for (var e = heading.NextElementSibling; e is not null && !Regex.IsMatch(e.LocalName, "^h[1-6]$"); e = e.NextElementSibling)
            if (e.Matches(lists))
                items.AddRange(e.Children.Where(c => c.LocalName == "li").Select(Text).Where(t => t.Length > 0));
        return items;
    }

    private static string Text(IElement e) => Spaces().Replace(e.TextContent, " ").Trim();

    /// <summary>"1 hr 45 min" → 1:45. Null for a range ("4–5 hr") or more than one time ("20 min prep plus 2 hr rise").</summary>
    private static TimeSpan? Time(string text)
    {
        var found = Durations().Matches(text);
        if (found.Count != 1 || Range().IsMatch(text)) return null;
        int Part(string name) => int.TryParse(found[0].Groups[name].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var time = new TimeSpan(Part("h"), Part("m"), 0);
        return time > TimeSpan.Zero ? time : null;
    }

    private const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Hour = @"(?:hours?|hrs?|horas?|heures?|h|èd\s?tan|è|時間|小时)(?!\p{Ll})";
    private const string Minute = @"(?:minutes?|minutos?|minit|mins?|分钟|分)(?!\p{Ll})";

    [GeneratedRegex("^(?:ingredient|ingrédient|engredyan|材料|食材|配料)", Any)] private static partial Regex IngredientHeading();
    [GeneratedRegex("^(?:prepar|prépar|modo de prepar|instructions|directions|method|作り方|下準備|做法|制作|准备)", Any)] private static partial Regex StepHeading();
    [GeneratedRegex(@"^(?:servings?|yield|porciones|rendimiento|portions?|rendement|pòsyon|kantite|porções|rendimento|分量|出来上がり|份量|产量)[^:：]{0,20}[:：]", Any)]
    private static partial Regex YieldLabel();
    [GeneratedRegex("prep|prép|準備|准备", Any)] private static partial Regex PrepWord();
    [GeneratedRegex("cook|bake|roast|cocción|horne|cuisson|kwi|cozimento|forno|調理|焼|烹|烤", Any)] private static partial Regex CookWord();
    [GeneratedRegex($@"(?<h>\d+)\s?{Hour}(?:\s?(?<m>\d+)\s?{Minute})?|(?<m>\d+)\s?{Minute}", Any)] private static partial Regex Durations();
    [GeneratedRegex(@"\d\s?(?:[-–—〜~/.]|à|a|to|ou|o|or|oswa)\s?\d", Any)] private static partial Regex Range();
    // A full stop only at the end of a sentence, not in "1.5".
    [GeneratedRegex(@"[|;；,，、。]|\.(?=\s|$)")] private static partial Regex Separators();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
