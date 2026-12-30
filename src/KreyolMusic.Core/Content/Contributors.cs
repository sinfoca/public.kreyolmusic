using KreyolMusic.Core.Routing;
using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>A writer, DJ, podcaster or musician who publishes on Kreyol Music (a tprofile with the
/// contributor or admin role). Only public profile fields.</summary>
public sealed record Contributor(Guid ProfileId, string Name, string? AvatarUrl, string? Bio,
    IReadOnlyList<string> Types, int ArticleCount)
{
    public string Slug => Contributors.SlugFor(Name);

    /// <summary>The bio translated automatically into the page's language, when there is one.</summary>
    public string? TranslatedBio { get; init; }
    public string? ShownBio => TranslatedBio ?? Bio;
}

/// <summary>The article's author when the author has a contributor profile.</summary>
public sealed record ContributorLink(Guid ProfileId, string Name)
{
    public string Slug => Contributors.SlugFor(Name);
}

public interface IContributorRepository
{
    Task<IReadOnlyList<Contributor>> GetContributorsAsync(CancellationToken ct = default);

    Task<Contributor?> GetContributorAsync(Guid profileId, CancellationToken ct = default);

    /// <summary>A page of the contributor's published articles, newest first.</summary>
    Task<NewsPage> GetArticlesAsync(Guid profileId, string lang, int page, int pageSize, CancellationToken ct = default);

    Task<ContributorLink?> GetArticleContributorAsync(long newsId, CancellationToken ct = default);
}

public static class Contributors
{
    public const int PageSize = 24;

    /// <summary>The contributor types used for filtering, in display order. The keys are the values
    /// stored in tprofile.category and used in ?type= on the live site.</summary>
    public static readonly IReadOnlyList<string> TypeKeys = ["journalist", "dj", "podcaster", "musician"];

    public static string SlugFor(string name) => Slug.From(name, "contributor");

    /// <summary>The known type keys of a profile, lowercased, in display order.</summary>
    public static IReadOnlyList<string> KnownTypes(IEnumerable<string?> stored)
    {
        var set = stored.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim().ToLowerInvariant()).ToHashSet();
        return TypeKeys.Where(set.Contains).ToList();
    }

    /// <summary>Two-letter initials for a profile without a photo.</summary>
    public static string Initials(string name) => Artists.Initials(name);
}

public sealed class NpgsqlContributorRepository(NpgsqlDataSource db) : IContributorRepository
{
    public async Task<IReadOnlyList<Contributor>> GetContributorsAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_contributor_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Contributor>();
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    public async Task<Contributor?> GetContributorAsync(Guid profileId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_contributor_item", P("p_profile_id", profileId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<NewsPage> GetArticlesAsync(Guid profileId, string lang, int page, int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        await using var cmd = Call(db, "public.fn_public_contributor_news_page",
            P("p_profile_id", profileId), P("p_lang", lang), P("p_limit", pageSize), P("p_offset", (page - 1) * pageSize));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArticleSummary>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            var title = r.GetString(6);
            var english = r.IsDBNull(8) ? null : r.GetString(8);
            total = r.GetInt64(9);
            list.Add(new ArticleSummary(
                r.GetInt64(0), r.GetInt16(1), r.GetString(5), title,
                r.IsDBNull(7) ? null : r.GetString(7),
                ArticleAssembler.HeroPath(r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                ArticleAssembler.SlugFor(lang, title, english)));
        }
        return new NewsPage(list, (int)total, page, pageSize);
    }

    public async Task<ContributorLink?> GetArticleContributorAsync(long newsId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_news_contributor", P("p_news_id", newsId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ContributorLink(r.GetGuid(0), r.GetString(1)) : null;
    }

    private static Contributor Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        r.IsDBNull(3) ? null : r.GetString(3),
        Contributors.KnownTypes(r.IsDBNull(4) ? [] : r.GetFieldValue<string[]>(4)),
        (int)r.GetInt64(5));
}
