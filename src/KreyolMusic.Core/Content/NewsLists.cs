namespace KreyolMusic.Core.Content;

/// <summary>An active news category with its active subcategories. Counts are published articles
/// in the culture being viewed (every culture on the global site).</summary>
public sealed record NewsCategory(int Id, string Title, int ArticleCount, IReadOnlyList<NewsSubcategory> Subcategories);

public sealed record NewsSubcategory(int Id, int CategoryId, string Title, int ArticleCount);

/// <summary>One page of a news list. SiteId 0 is every culture.</summary>
public sealed record NewsListQuery(int SiteId, string Lang, int? CategoryId = null, int? SubcategoryId = null,
    int Page = 1, int PageSize = NewsListQuery.DefaultPageSize, string? Search = null)
{
    public const int DefaultPageSize = 24;
    public const int MaxSearchLength = 100;
    /// <summary>Enough to read every article in a few queries (StoryCatalog). Pages of the site stay with their own small sizes.</summary>
    public const int MaxPageSize = 2000;
}

public sealed record NewsPage(IReadOnlyList<ArticleSummary> Items, int Total, int Page, int PageSize)
{
    public int PageCount => Total == 0 ? 1 : (Total + PageSize - 1) / PageSize;
    public bool HasNewer => Page > 1;
    public bool HasOlder => Page < PageCount;
}

public static class NewsTaxonomy
{
    public static NewsSubcategory? FindSubcategory(IReadOnlyList<NewsCategory> categories, int subcategoryId) =>
        categories.SelectMany(c => c.Subcategories).FirstOrDefault(s => s.Id == subcategoryId);

    /// <summary>Escapes LIKE wildcards so a search for "100%" finds that text.</summary>
    public static string LikePattern(string? search)
    {
        var s = (search ?? "").Trim();
        if (s.Length == 0) return "";
        if (s.Length > NewsListQuery.MaxSearchLength) s = s[..NewsListQuery.MaxSearchLength];
        return "%" + s.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
    }
}
