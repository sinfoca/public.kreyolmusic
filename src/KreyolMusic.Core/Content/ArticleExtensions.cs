using KreyolMusic.Core.Routing;

namespace KreyolMusic.Core.Content;

public static class ArticleExtensions
{
    /// <summary>Canonical slug of this article for a URL in <paramref name="urlLang"/>.</summary>
    public static string SlugFor(this Article a, string urlLang)
    {
        var title = a.TitlesByLang.TryGetValue(urlLang, out var t) ? t : a.Title;
        return ArticleAssembler.SlugFor(urlLang, title, a.EnglishTitle);
    }

    /// <summary>True when the article has its own text in <paramref name="lang"/>.</summary>
    public static bool HasLanguage(this Article a, string lang) => a.TitlesByLang.ContainsKey(lang);
}
