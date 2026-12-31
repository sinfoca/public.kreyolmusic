using KreyolMusic.Core.Routing;
using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>Reads public content from the production database. Only published rows
/// (news_status and review_status both 'published') are ever returned.</summary>
public sealed class NpgsqlContentRepository(NpgsqlDataSource db) : IContentRepository
{
    public async Task<IReadOnlyList<Site>> GetSitesAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_site_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Site>();
        while (await r.ReadAsync(ct))
            list.Add(new Site(r.GetInt32(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
        return list;
    }

    public async Task<Article?> GetArticleAsync(long newsId, string lang, CancellationToken ct = default)
    {
        // All translations in one round trip; the requested language wins, then the original text.
        await using var cmd = Call(db, "public.fn_public_news_item", P("p_news_id", newsId), P("p_lang", lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);

        var rows = new List<Row>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new Row(
                NewsId: r.GetInt64(0),
                SiteId: r.GetInt16(1),
                Media: r.IsDBNull(2) ? null : r.GetString(2),
                MediaContent: r.IsDBNull(3) ? null : r.GetString(3),
                PublishedAt: r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                SubcategoryId: r.IsDBNull(5) ? null : r.GetInt32(5),
                CategoryId: r.IsDBNull(6) ? null : r.GetInt32(6),
                Lang: r.GetString(7),
                Title: r.GetString(8),
                Summary: r.IsDBNull(9) ? null : r.GetString(9),
                Body: r.IsDBNull(10) ? null : r.GetString(10),
                IsOriginal: r.GetBoolean(11),
                SubTitle: r.IsDBNull(12) ? null : r.GetString(12),
                CatTitle: r.IsDBNull(13) ? null : r.GetString(13),
                Author: r.IsDBNull(14) ? null : r.GetString(14)));
        }
        return ArticleAssembler.Assemble(rows, lang);
    }

    public async Task<IReadOnlyList<ArticleSummary>> GetLatestArticlesAsync(int siteId, string lang, int limit,
        CancellationToken ct = default) =>
        (await GetNewsPageAsync(new NewsListQuery(siteId, lang, PageSize: limit), ct)).Items;

    public async Task<NewsPage> GetNewsPageAsync(NewsListQuery q, CancellationToken ct = default)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, NewsListQuery.MaxPageSize);
        // 0 and '' mean "no filter" so every parameter keeps a fixed type.
        await using var cmd = Call(db, "public.fn_public_news_page",
            P("p_site_id", q.SiteId), P("p_lang", q.Lang),
            P("p_category_id", q.CategoryId ?? 0), P("p_subcategory_id", q.SubcategoryId ?? 0),
            P("p_pattern", NewsTaxonomy.LikePattern(q.Search)),
            P("p_limit", size), P("p_offset", (page - 1) * size));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArticleSummary>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            total = r.GetInt64(9);
            list.Add(ReadSummary(r, q.Lang));
        }
        return new NewsPage(list, (int)total, page, size);
    }

    /// <summary>A row with the first nine columns of fn_public_news_page.</summary>
    internal static ArticleSummary ReadSummary(NpgsqlDataReader r, string lang)
    {
        var title = r.GetString(6);
        return new ArticleSummary(
            r.GetInt64(0), r.GetInt16(1), r.GetString(5), title,
            r.IsDBNull(7) ? null : r.GetString(7),
            ArticleAssembler.HeroPath(r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)),
            r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
            ArticleAssembler.SlugFor(lang, title, r.IsDBNull(8) ? null : r.GetString(8)));
    }

    public async Task<IReadOnlyList<NewsCategory>> GetCategoriesAsync(int siteId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_news_category_list", P("p_site_id", siteId), P("p_lang", lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<(int CatId, string CatTitle, NewsSubcategory Sub)>();
        while (await r.ReadAsync(ct))
        {
            var catId = r.GetInt32(0);
            rows.Add((catId, r.GetString(1).Trim(),
                new NewsSubcategory(r.GetInt32(2), catId, r.GetString(3).Trim(), (int)r.GetInt64(4))));
        }
        return rows.GroupBy(x => (x.CatId, x.CatTitle))
            .Select(g => new NewsCategory(g.Key.CatId, g.Key.CatTitle, g.Sum(x => x.Sub.ArticleCount),
                g.Select(x => x.Sub).ToList()))
            .ToList();
    }

    internal sealed record Row(long NewsId, int SiteId, string? Media, string? MediaContent,
        DateTimeOffset? PublishedAt, int? SubcategoryId, int? CategoryId, string Lang, string Title,
        string? Summary, string? Body, bool IsOriginal, string? SubTitle, string? CatTitle, string? Author);
}

/// <summary>Turns the per-language rows of one article into an <see cref="Article"/>. Kept separate
/// from the SQL so the fallback rules can be unit-tested.</summary>
internal static class ArticleAssembler
{
    public static Article? Assemble(IReadOnlyList<NpgsqlContentRepository.Row> rows, string lang)
    {
        if (rows.Count == 0) return null;

        var original = rows.FirstOrDefault(x => x.IsOriginal)
                       ?? rows.FirstOrDefault(x => x.Lang == Languages.Default)
                       ?? rows[0];
        var chosen = rows.FirstOrDefault(x => x.Lang == lang) ?? original;
        var titles = rows
            .Where(x => Languages.IsSupported(x.Lang))
            .GroupBy(x => x.Lang)
            .ToDictionary(g => g.Key, g => g.First().Title);

        return new Article
        {
            NewsId = chosen.NewsId,
            SiteId = chosen.SiteId,
            Lang = chosen.Lang,
            Title = chosen.Title,
            Summary = chosen.Summary,
            BodyHtml = chosen.Body,
            OriginalLang = original.Lang,
            EnglishTitle = titles.GetValueOrDefault(Languages.Default),
            HeroImagePath = HeroPath(chosen.Media, chosen.MediaContent),
            PublishedAt = chosen.PublishedAt,
            CategoryId = chosen.CategoryId,
            CategoryTitle = chosen.CatTitle,
            SubcategoryId = chosen.SubcategoryId,
            SubcategoryTitle = chosen.SubTitle,
            AuthorName = chosen.Author,
            TitlesByLang = titles,
        };
    }

    /// <summary>news_media 'i' means news_media_content holds a Storage path.</summary>
    public static string? HeroPath(string? media, string? content) =>
        media == "i" && !string.IsNullOrWhiteSpace(content) ? content.Trim() : null;

    /// <summary>Slug in the URL's language; zh/ja (and titles with no Latin letters) use the English title.</summary>
    public static string SlugFor(string urlLang, string title, string? englishTitle)
    {
        if (Languages.UsesEnglishSlug(urlLang) && !string.IsNullOrWhiteSpace(englishTitle))
            return Slug.From(englishTitle, "article");
        var slug = Slug.From(title, "");
        return slug.Length > 0 ? slug : Slug.From(englishTitle, "article");
    }
}
