namespace KreyolMusic.Core.Content;

public interface IContentRepository
{
    /// <summary>Active culture sites, keyed by site_id.</summary>
    Task<IReadOnlyList<Site>> GetSitesAsync(CancellationToken ct = default);

    /// <summary>A published article in <paramref name="lang"/>, or in its original language when that
    /// translation does not exist. Null when the article does not exist or is not published.</summary>
    Task<Article?> GetArticleAsync(long newsId, string lang, CancellationToken ct = default);

    /// <summary>Latest published articles. siteId 0 = the global site's list (all cultures);
    /// siteId 1+ = that culture only.</summary>
    Task<IReadOnlyList<ArticleSummary>> GetLatestArticlesAsync(int siteId, string lang, int limit,
        CancellationToken ct = default);

    /// <summary>Active categories with their active subcategories, titled in <paramref name="lang"/>,
    /// with published-article counts for one culture (siteId 0 = every culture).</summary>
    Task<IReadOnlyList<NewsCategory>> GetCategoriesAsync(int siteId, string lang, CancellationToken ct = default);

    /// <summary>One page of published articles, newest first.</summary>
    Task<NewsPage> GetNewsPageAsync(NewsListQuery query, CancellationToken ct = default);
}
