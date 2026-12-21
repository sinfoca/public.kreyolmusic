using Npgsql;

namespace KreyolMusic.Core.Content;

/// <summary>Reads the public artist directory. "Public" means active, marked as collaborating, and not
/// a Kreyol Music staff profile (staff roles have ar_is_staff). That matches the live site's 116 artists.</summary>
public sealed class NpgsqlArtistRepository(NpgsqlDataSource db) : IArtistRepository
{
    internal const string PublicArtist = """
        a.artist_status = 'ac' and coalesce(a.artist_collaborating, false)
        and not exists (select 1 from public.tartistrolelink sl join public.tartistrole sr on sr.ar_id = sl.ar_id
                        where sl.artist_id = a.artist_id and sl.arlink_status = 'active' and coalesce(sr.ar_is_staff, false))
        """;

    // The artist's main role: the primary link first, then the role order.
    private const string MainRole = """
        left join lateral (
            select coalesce(rl.arl_title, r.ar_title) as title
            from public.tartistrolelink l
            join public.tartistrole r on r.ar_id = l.ar_id and r.ar_status = 'active'
            left join public.tartistrole_localized rl on rl.ar_id = r.ar_id and rl.arl_lang = @lang
            where l.artist_id = a.artist_id and l.arlink_status = 'active'
            order by coalesce(l.arlink_is_primary, false) desc, r.ar_order, r.ar_id
            limit 1) role on true
        """;

    public async Task<IReadOnlyList<ArtistRole>> GetRolesAsync(int siteId, string lang, CancellationToken ct = default)
    {
        var sql = $"""
            select r.ar_id::int, lower(btrim(r.ar_key)), btrim(coalesce(rl.arl_title, r.ar_title)), count(distinct a.artist_id)
            from public.tartistrole r
            join public.tartistrolelink l on l.ar_id = r.ar_id and l.arlink_status = 'active'
            join public.tartist a on a.artist_id = l.artist_id
            left join public.tartistrole_localized rl on rl.ar_id = r.ar_id and rl.arl_lang = @lang
            where r.ar_status = 'active' and not coalesce(r.ar_is_staff, false)
              and (@site = 0 or a.site_id = @site)
              and {PublicArtist}
            group by r.ar_id, r.ar_key, rl.arl_title, r.ar_title, r.ar_order
            order by r.ar_order, r.ar_id
            """;
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("site", siteId);
        cmd.Parameters.AddWithValue("lang", lang);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArtistRole>();
        while (await r.ReadAsync(ct)) list.Add(new ArtistRole(r.GetInt32(0), r.GetString(1), r.GetString(2), (int)r.GetInt64(3)));
        return list;
    }

    public async Task<ArtistPage> GetArtistsPageAsync(ArtistListQuery q, CancellationToken ct = default)
    {
        var sql = $"""
            select a.artist_id::int, a.site_id, btrim(a.artist_name), a.artist_img_url, role.title, count(*) over ()
            from public.tartist a
            {MainRole}
            where {PublicArtist}
              and (@site = 0 or a.site_id = @site)
              and (@role = 0 or exists (select 1 from public.tartistrolelink f
                                        where f.artist_id = a.artist_id and f.ar_id = @role and f.arlink_status = 'active'))
              and (@pattern = '' or a.artist_name ilike @pattern)
            order by upper(btrim(a.artist_name)), a.artist_id
            limit @limit offset @offset
            """;
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("site", q.SiteId);
        cmd.Parameters.AddWithValue("lang", q.Lang);
        cmd.Parameters.AddWithValue("role", q.RoleId ?? 0);
        cmd.Parameters.AddWithValue("pattern", NewsTaxonomy.LikePattern(q.Search));
        cmd.Parameters.AddWithValue("limit", size);
        cmd.Parameters.AddWithValue("offset", (page - 1) * size);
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
        var sql = $"""
            select a.artist_id::int, a.site_id, btrim(a.artist_name), a.artist_img_url, a.artist_position,
                   lower(coalesce(a.artist_type, '')), a.artist_is_solo,
                   a.artist_spotify_url, a.artist_youtube_url, a.artist_applepodcast_url, a.artist_instagram_url,
                   a.artist_facebook_url, a.artist_tiktok_url, a.artist_x_url, a.artist_linkedin, a.artist_website_url,
                   bio.al_lang, bio.al_description, a.artist_desc,
                   (select array_agg(btrim(coalesce(rl.arl_title, r.ar_title)) order by coalesce(l.arlink_is_primary, false) desc, r.ar_order)
                    from public.tartistrolelink l
                    join public.tartistrole r on r.ar_id = l.ar_id and r.ar_status = 'active'
                    left join public.tartistrole_localized rl on rl.ar_id = r.ar_id and rl.arl_lang = @lang
                    where l.artist_id = a.artist_id and l.arlink_status = 'active'),
                   (select array_agg(lower(btrim(r.ar_key)))
                    from public.tartistrolelink l join public.tartistrole r on r.ar_id = l.ar_id
                    where l.artist_id = a.artist_id and l.arlink_status = 'active')
            from public.tartist a
            -- The biography in the page language, else the original, else English.
            left join lateral (
                select x.al_lang, x.al_description
                from public.tartist_localized x
                where x.artist_id = a.artist_id and btrim(coalesce(x.al_description, '')) <> ''
                order by (x.al_lang = @lang) desc, coalesce(x.is_original_version, false) desc, (x.al_lang = 'en') desc, x.al_id
                limit 1) bio on true
            where a.artist_id = @id and {PublicArtist}
            """;
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("id", artistId);
        cmd.Parameters.AddWithValue("lang", lang);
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
        const string songsSql = $"""
            select t.track_id, t.title, t.release_id, btrim(rel.release_title), rel.release_date, t.n::int
            from (select t.track_id, btrim(t.track_title) as title, t.release_id::bigint as release_id,
                         row_number() over (partition by t.release_id order by t.track_id) as n
                  from public.ttrack t
                  where t.track_status = 'ac' and btrim(coalesce(t.track_title, '')) <> '') t
            join public.ttrackartist ta on ta.track_id = t.track_id
            join public.trelease rel on rel.release_id = t.release_id
            where ta.artist_id = @id and {NpgsqlMusicRepository.PublicRelease}
            """;
        await using var songs = db.CreateCommand(songsSql);
        songs.Parameters.AddWithValue("id", artistId);
        await using var s = await songs.ExecuteReaderAsync(ct);
        var tracks = new List<ArtistTrack>();
        while (await s.ReadAsync(ct))
            tracks.Add(new ArtistTrack(s.GetInt32(0), s.GetString(1), s.GetInt64(2), s.IsDBNull(3) ? "" : s.GetString(3),
                Music.CleanDate(s.IsDBNull(4) ? null : s.GetFieldValue<DateOnly>(4)), s.GetInt32(5)));
        return artist with { Songs = Artists.GroupSongs(tracks) };
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
