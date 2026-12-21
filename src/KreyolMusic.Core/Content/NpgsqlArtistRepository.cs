using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

/// <summary>Reads the public artist directory through the fn_public_artist_* functions. "Public" means active, marked as collaborating, and not
/// a Kreyol Music staff profile (staff roles have ar_is_staff). That matches the live site's 116 artists.</summary>
public sealed class NpgsqlArtistRepository(NpgsqlDataSource db) : IArtistRepository
{
    public async Task<IReadOnlyList<ArtistRole>> GetRolesAsync(int siteId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_artist_role_list", P("p_site_id", siteId), P("p_lang", lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArtistRole>();
        while (await r.ReadAsync(ct)) list.Add(new ArtistRole(r.GetInt32(0), r.GetString(1), r.GetString(2), (int)r.GetInt64(3)));
        return list;
    }

    public async Task<ArtistPage> GetArtistsPageAsync(ArtistListQuery q, CancellationToken ct = default)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);
        await using var cmd = Call(db, "public.fn_public_artist_page",
            P("p_site_id", q.SiteId), P("p_lang", q.Lang), P("p_role_id", q.RoleId ?? 0),
            P("p_pattern", NewsTaxonomy.LikePattern(q.Search)), P("p_limit", size), P("p_offset", (page - 1) * size));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArtistSummary>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            total = r.GetInt64(5);
            list.Add(new ArtistSummary(r.GetInt32(0), r.GetInt32(1), r.GetString(2), Str(r, 3), Str(r, 4)?.Trim()));
        }
        return new ArtistPage(list, (int)total, page, size);
    }

    public async Task<Artist?> GetArtistAsync(int artistId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_artist_item", P("p_artist_id", artistId), P("p_lang", lang));
        Artist? artist;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            var type = r.GetString(5);
            var roleKeys = r.IsDBNull(20) ? [] : r.GetFieldValue<string[]>(20);
            var links = new Dictionary<string, string?>
            {
                ["Spotify"] = Artists.CheckLink("Spotify", Str(r, 7)),
                ["YouTube"] = Artists.CheckLink("YouTube", Str(r, 8)),
                ["Apple Podcasts"] = Artists.CheckLink("Apple Podcasts", Str(r, 9)),
                ["Instagram"] = Artists.CheckLink("Instagram", Str(r, 10)),
                ["Facebook"] = Artists.CheckLink("Facebook", Str(r, 11)),
                ["TikTok"] = Artists.CheckLink("TikTok", Str(r, 12)),
                ["X"] = Artists.CheckLink("X", Str(r, 13)),
                ["LinkedIn"] = Artists.CheckLink("LinkedIn", Str(r, 14)),
                ["Website"] = Artists.CheckLink("Website", Str(r, 15)),
            };
            var bio = Str(r, 17);
            var bioLang = Str(r, 16);
            if (bio is null && !string.IsNullOrWhiteSpace(Str(r, 18)))
            {
                bio = Str(r, 18);
                bioLang = null; // artist_desc has no language; treated as the original text
            }
            artist = new Artist
            {
                ArtistId = r.GetInt32(0),
                SiteId = r.GetInt32(1),
                Name = r.GetString(2),
                ImagePath = Str(r, 3),
                Position = Str(r, 4)?.Trim(),
                IsGroup = type is "band" or "group" || roleKeys.Contains("band"),
                Roles = r.IsDBNull(19) ? [] : r.GetFieldValue<string[]>(19).Distinct().ToList(),
                BioHtml = Artists.NormalizeBio(bio),
                BioLang = bioLang,
                Links = links.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!),
            };
        }

        // Numbered as on the release page: its active, titled tracks in track_id order.
        await using var songs = Call(db, "public.fn_public_artist_song_list", P("p_artist_id", artistId));
        await using var s = await songs.ExecuteReaderAsync(ct);
        var tracks = new List<ArtistTrack>();
        while (await s.ReadAsync(ct))
            tracks.Add(new ArtistTrack(s.GetInt32(0), s.GetString(1), s.GetInt64(2), s.IsDBNull(3) ? "" : s.GetString(3),
                Music.CleanDate(s.IsDBNull(4) ? null : s.GetFieldValue<DateOnly>(4)), s.GetInt32(5)));
        return artist with { Songs = Artists.GroupSongs(tracks) };
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
