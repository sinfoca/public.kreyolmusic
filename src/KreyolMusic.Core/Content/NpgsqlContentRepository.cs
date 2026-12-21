using KreyolMusic.Core.Routing;
using Npgsql;

namespace KreyolMusic.Core.Content;

/// <summary>Reads public content from the production database. Only published rows
/// (news_status and review_status both 'published') are ever returned.</summary>
public sealed class NpgsqlContentRepository(NpgsqlDataSource db) : IContentRepository
{
    public async Task<IReadOnlyList<Site>> GetSitesAsync(CancellationToken ct = default)
    {
        const string sql = """
            select site_id, site_key, btrim(site_name), site_logo_url
            from public.tsite
            where site_status = 'ac'
            order by site_id
            """;
        await using var cmd = db.CreateCommand(sql);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Site>();
        while (await r.ReadAsync(ct))
            list.Add(new Site(r.GetInt32(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
        return list;
    }

    public async Task<Article?> GetArticleAsync(long newsId, string lang, CancellationToken ct = default)
    {
        // All translations in one round trip; the requested language wins, then the original text.
        const string sql = """
            select n.news_id, n.site_id, n.news_media, n.news_media_content, n.published_at,
                   n.article_subcategory_id, sc.articlecategory_id,
                   l.nl_lang, l.nl_title, l.nl_short_description, l.nl_description,
                   coalesce(l.is_original_text, false) as is_original,
                   coalesce(scl.asc_title, scl_en.asc_title, sc.articlesubcategory_name) as sub_title,
                   coalesce(cl.cl_title, cl_en.cl_title, c.articlecategory_name) as cat_title,
                   p.display_name
            from public.tnews n
            join public.tnews_localized l on l.news_id = n.news_id
            left join public.tarticlesubcategory sc on sc.articlesubcategory_id = n.article_subcategory_id
            left join public.tarticlecategory c on c.articlecategory_id = sc.articlecategory_id
            left join public.tarticlesubcategory_localized scl
                   on scl.articlesubcategory_id = sc.articlesubcategory_id and scl.asc_lang = @tlang
            left join public.tarticlesubcategory_localized scl_en
                   on scl_en.articlesubcategory_id = sc.articlesubcategory_id and scl_en.asc_lang = 'en'
            left join public.tarticlecategory_localized cl
                   on cl.articlecategory_id = c.articlecategory_id and cl.cl_lang = @tlang
            left join public.tarticlecategory_localized cl_en
                   on cl_en.articlecategory_id = c.articlecategory_id and cl_en.cl_lang = 'en'
            left join public.tprofile p on p.id = n.author_id
            where n.news_id = @id
              and n.news_status = 'published'
              and n.review_status = 'published'
            order by l.nl_id
            """;
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("id", newsId);
        cmd.Parameters.AddWithValue("lang", lang);
        cmd.Parameters.AddWithValue("tlang", Languages.TaxonomyCode(lang));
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
        // 0 and '' mean "no filter" so every parameter keeps a fixed type.
        const string sql = """
            select n.news_id, n.site_id, n.news_media, n.news_media_content, n.published_at,
                   coalesce(l.nl_lang, o.nl_lang), coalesce(l.nl_title, o.nl_title),
                   coalesce(l.nl_short_description, o.nl_short_description),
                   en.nl_title,
                   count(*) over () as total
            from public.tnews n
            left join public.tarticlesubcategory sc on sc.articlesubcategory_id = n.article_subcategory_id
            left join public.tnews_localized l on l.news_id = n.news_id and l.nl_lang = @lang
            left join lateral (
                select x.nl_lang, x.nl_title, x.nl_short_description
                from public.tnews_localized x
                where x.news_id = n.news_id
                order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
                limit 1) o on true
            left join public.tnews_localized en on en.news_id = n.news_id and en.nl_lang = 'en'
            where n.news_status = 'published'
              and n.review_status = 'published'
              and (@site = 0 or n.site_id = @site)
              and (@cat = 0 or sc.articlecategory_id = @cat)
              and (@sub = 0 or n.article_subcategory_id = @sub)
              and coalesce(l.nl_title, o.nl_title) is not null
              and (@pattern = '' or coalesce(l.nl_title, o.nl_title) ilike @pattern
                   or coalesce(l.nl_short_description, o.nl_short_description) ilike @pattern)
            order by n.published_at desc nulls last, n.news_id desc
            limit @limit offset @offset
            """;
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("lang", q.Lang);
        cmd.Parameters.AddWithValue("site", q.SiteId);
        cmd.Parameters.AddWithValue("cat", q.CategoryId ?? 0);
        cmd.Parameters.AddWithValue("sub", q.SubcategoryId ?? 0);
        cmd.Parameters.AddWithValue("pattern", NewsTaxonomy.LikePattern(q.Search));
        cmd.Parameters.AddWithValue("limit", size);
        cmd.Parameters.AddWithValue("offset", (page - 1) * size);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArticleSummary>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            var textLang = r.GetString(5);
            var title = r.GetString(6);
            var english = r.IsDBNull(8) ? null : r.GetString(8);
            total = r.GetInt64(9);
            list.Add(new ArticleSummary(
                r.GetInt64(0), r.GetInt16(1), textLang, title,
                r.IsDBNull(7) ? null : r.GetString(7),
                ArticleAssembler.HeroPath(r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                ArticleAssembler.SlugFor(q.Lang, title, english)));
        }
        return new NewsPage(list, (int)total, page, size);
    }

    public async Task<IReadOnlyList<NewsCategory>> GetCategoriesAsync(int siteId, string lang, CancellationToken ct = default)
    {
        const string sql = """
            with counts as (
                select n.article_subcategory_id as sub_id, count(*) as n
                from public.tnews n
                where n.news_status = 'published' and n.review_status = 'published'
                  and (@site = 0 or n.site_id = @site)
                group by n.article_subcategory_id)
            select c.articlecategory_id,
                   coalesce(cl.cl_title, cl_en.cl_title, c.articlecategory_name),
                   sc.articlesubcategory_id,
                   coalesce(scl.asc_title, scl_en.asc_title, sc.articlesubcategory_name),
                   coalesce(k.n, 0)
            from public.tarticlecategory c
            join public.tarticlesubcategory sc
              on sc.articlecategory_id = c.articlecategory_id and sc.articlesubcategory_status = 'ac'
            left join counts k on k.sub_id = sc.articlesubcategory_id
            left join public.tarticlecategory_localized cl
                   on cl.articlecategory_id = c.articlecategory_id and cl.cl_lang = @tlang
            left join public.tarticlecategory_localized cl_en
                   on cl_en.articlecategory_id = c.articlecategory_id and cl_en.cl_lang = 'en'
            left join public.tarticlesubcategory_localized scl
                   on scl.articlesubcategory_id = sc.articlesubcategory_id and scl.asc_lang = @tlang
            left join public.tarticlesubcategory_localized scl_en
                   on scl_en.articlesubcategory_id = sc.articlesubcategory_id and scl_en.asc_lang = 'en'
            where c.articlecategory_status = 'ac'
            order by c.articlecategory_id, sc.articlesubcategory_id
            """;
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("site", siteId);
        cmd.Parameters.AddWithValue("tlang", Languages.TaxonomyCode(lang));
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
