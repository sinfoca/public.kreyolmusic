namespace KreyolMusic.Core.Content;

/// <summary>A culture site (tsite). site_id 0 is the global site and has no row.</summary>
public sealed record Site(int SiteId, string Key, string Name, string? FlagPath);

/// <summary>One published article in one language, with the facts every page around it needs.</summary>
public sealed record Article
{
    public required long NewsId { get; init; }
    public required int SiteId { get; init; }

    /// <summary>Language of the text actually returned (may differ from the requested one).</summary>
    public required string Lang { get; init; }
    public required string Title { get; init; }
    public string? Summary { get; init; }
    public string? BodyHtml { get; init; }

    /// <summary>Language the article was originally written in.</summary>
    public required string OriginalLang { get; init; }

    /// <summary>English title, used to build slugs for zh/ja.</summary>
    public string? EnglishTitle { get; init; }

    /// <summary>Storage object path such as "kreyolmusic/img/x.jpg", or null.</summary>
    public string? HeroImagePath { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    public int? CategoryId { get; init; }
    public string? CategoryTitle { get; init; }
    public int? SubcategoryId { get; init; }
    public string? SubcategoryTitle { get; init; }
    public string? AuthorName { get; init; }

    /// <summary>Every language this article has text in, with that language's title.</summary>
    public required IReadOnlyDictionary<string, string> TitlesByLang { get; init; }
}

public sealed record ArticleSummary(long NewsId, int SiteId, string Lang, string Title, string? Summary,
    string? HeroImagePath, DateTimeOffset? PublishedAt, string Slug);
