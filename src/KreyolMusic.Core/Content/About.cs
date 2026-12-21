using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>A Kreyol Music team member: an artist profile with a staff role.</summary>
public sealed record TeamMember(int ArtistId, string Name, string? ImagePath, string RoleTitle);

/// <summary>One photo of a gallery: a published article whose image is the photo and whose title is the caption.</summary>
public sealed record GalleryPhoto(long NewsId, string ImagePath, string Caption, string Slug);

public sealed record Gallery(IReadOnlyList<GalleryPhoto> Photos, int Total);

public interface IAboutRepository
{
    Task<IReadOnlyList<TeamMember>> GetTeamAsync(string lang, CancellationToken ct = default);

    /// <summary>Of these artist ids, the ones with a public profile: id → name.</summary>
    Task<IReadOnlyDictionary<int, string>> GetPublicArtistNamesAsync(IReadOnlyCollection<int> artistIds,
        CancellationToken ct = default);

    /// <summary>Photos from one news subcategory, e.g. the live-productions archive.</summary>
    Task<Gallery> GetGalleryAsync(int subcategoryId, string lang, int limit, CancellationToken ct = default);
}

public sealed class NpgsqlAboutRepository(NpgsqlDataSource db) : IAboutRepository
{
    public async Task<IReadOnlyList<TeamMember>> GetTeamAsync(string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_team_list", P("p_lang", lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TeamMember>();
        while (await r.ReadAsync(ct))
            list.Add(new TeamMember(r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3)));
        return list;
    }

    public async Task<IReadOnlyDictionary<int, string>> GetPublicArtistNamesAsync(IReadOnlyCollection<int> artistIds,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_artist_link_list", P("p_artist_ids", artistIds.ToArray()));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var map = new Dictionary<int, string>();
        while (await r.ReadAsync(ct)) map[r.GetInt32(0)] = r.GetString(1);
        return map;
    }

    public async Task<Gallery> GetGalleryAsync(int subcategoryId, string lang, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_news_gallery_list",
            P("p_subcategory_id", subcategoryId), P("p_lang", lang), P("p_limit", limit));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<GalleryPhoto>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            total = r.GetInt64(4);
            var caption = r.GetString(2);
            var english = r.IsDBNull(3) ? null : r.GetString(3);
            list.Add(new GalleryPhoto(r.GetInt64(0), r.GetString(1), caption, ArticleAssembler.SlugFor(lang, caption, english)));
        }
        return new Gallery(list, (int)total);
    }
}
