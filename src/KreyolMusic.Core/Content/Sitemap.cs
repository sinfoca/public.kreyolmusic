using KreyolMusic.Core.Routing;
using Npgsql;

namespace KreyolMusic.Core.Content;

/// <summary>One article, event or artist for the sitemap: its URL slug in every language it is
/// published in, and its title in each (used by the Google News sitemap).</summary>
public sealed record SitemapItem(long Id, DateTimeOffset? PublishedAt, string OriginalLang,
    IReadOnlyDictionary<string, string> SlugsByLang, IReadOnlyDictionary<string, string> TitlesByLang);

public interface ISitemapSource
{
    Task<IReadOnlyList<SitemapItem>> GetArticlesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SitemapItem>> GetEventsAsync(CancellationToken ct = default);

    /// <summary>Artist pages exist in every language (the name is the slug).</summary>
    Task<IReadOnlyList<SitemapItem>> GetArtistsAsync(CancellationToken ct = default);
}

public sealed class NpgsqlSitemapSource(NpgsqlDataSource db) : ISitemapSource
{
    public Task<IReadOnlyList<SitemapItem>> GetArticlesAsync(CancellationToken ct = default) => ReadTranslatedAsync("""
        select n.news_id::bigint, n.published_at, l.nl_lang, btrim(l.nl_title), coalesce(l.is_original_text, false)
        from public.tnews n
        join public.tnews_localized l on l.news_id = n.news_id and nullif(btrim(l.nl_title), '') is not null
        where n.news_status = 'published' and n.review_status = 'published'
        order by n.published_at desc nulls last, n.news_id desc, l.nl_id
        """, ArticleAssembler.SlugFor, ct);

    public Task<IReadOnlyList<SitemapItem>> GetEventsAsync(CancellationToken ct = default) => ReadTranslatedAsync($"""
        select e.event_id::bigint, null::timestamptz, l.el_lang, btrim(l.el_title), coalesce(l.is_original_version, false)
        from public.tevent e
        join public.tevent_localized l on l.event_id = e.event_id and nullif(btrim(l.el_title), '') is not null
        where {NpgsqlEventRepository.Visible}
        order by e.event_date_start desc nulls last, e.event_id desc, l.el_id
        """, EventSlugs.For, ct);

    public async Task<IReadOnlyList<SitemapItem>> GetArtistsAsync(CancellationToken ct = default)
    {
        var sql = $"""
            select a.artist_id::bigint, btrim(a.artist_name)
            from public.tartist a
            where {NpgsqlArtistRepository.PublicArtist}
            order by a.artist_id
            """;
        await using var cmd = db.CreateCommand(sql);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<SitemapItem>();
        while (await r.ReadAsync(ct))
        {
            var name = r.GetString(1);
            var slug = Artists.SlugFor(name);
            list.Add(new SitemapItem(r.GetInt64(0), null, Languages.Default,
                Languages.All.ToDictionary(l => l, _ => slug), Languages.All.ToDictionary(l => l, _ => name)));
        }
        return list;
    }

    private async Task<IReadOnlyList<SitemapItem>> ReadTranslatedAsync(string sql,
        Func<string, string, string?, string> slugFor, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<(long Id, DateTimeOffset? At, string Lang, string Title, bool Original)>();
        while (await r.ReadAsync(ct))
            rows.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetFieldValue<DateTimeOffset>(1), r.GetString(2),
                r.GetString(3), r.GetBoolean(4)));
        return Assemble(rows, slugFor);
    }

    /// <summary>Groups per-language rows into items, keeping only the site's languages.</summary>
    internal static IReadOnlyList<SitemapItem> Assemble(
        IReadOnlyList<(long Id, DateTimeOffset? At, string Lang, string Title, bool Original)> rows,
        Func<string, string, string?, string> slugFor) =>
        rows.GroupBy(x => x.Id)
            .Select(g =>
            {
                var titles = g.Where(x => Languages.IsSupported(x.Lang)).GroupBy(x => x.Lang)
                    .ToDictionary(x => x.Key, x => x.First().Title);
                if (titles.Count == 0) return null;
                var english = titles.GetValueOrDefault(Languages.Default);
                var original = g.FirstOrDefault(x => x.Original && titles.ContainsKey(x.Lang)).Lang
                               ?? (english is not null ? Languages.Default : titles.Keys.First());
                var slugs = titles.ToDictionary(kv => kv.Key, kv => slugFor(kv.Key, kv.Value, english));
                return new SitemapItem(g.Key, g.First().At, original, slugs, titles);
            })
            .Where(x => x is not null)
            .Select(x => x!)
            .ToList();
}
