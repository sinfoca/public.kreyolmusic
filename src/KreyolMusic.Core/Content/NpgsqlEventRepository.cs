using Npgsql;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Core.Content;

public interface IEventRepository
{
    Task<Event?> GetEventAsync(long eventId, string lang, CancellationToken ct = default);

    /// <summary>All published events of a culture (siteId &gt; 0) or of every culture (0).</summary>
    Task<IReadOnlyList<EventSummary>> GetEventsAsync(int siteId, string lang, int limit = 500, CancellationToken ct = default);
}

/// <summary>Reads tevent / tevent_localized. An event is public when review_status is 'published'
/// and event_status is 'ac' or 'published' (any case); 'deleted' and pending rows never show.</summary>
public sealed class NpgsqlEventRepository(NpgsqlDataSource db) : IEventRepository
{
    internal const string Visible =
        "e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')";

    public async Task<Event?> GetEventAsync(long eventId, string lang, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            select e.event_id, e.site_id, e.event_date_start, e.event_date_end, coalesce(lower(e.object_category), 'event'),
                   e.event_media, e.event_media_content, e.event_action_url,
                   e.event_x_url, e.event_instagram_url, e.event_facebook_url, e.event_tiktok_url,
                   l.el_lang, l.el_title, l.el_short_description, l.el_description, l.el_action_text,
                   coalesce(l.is_original_version, false)
            from public.tevent e
            join public.tevent_localized l on l.event_id = e.event_id
            where e.event_id = @id and {Visible} and e.event_date_start is not null
              and nullif(btrim(l.el_title), '') is not null
            order by l.el_id
            """);
        cmd.Parameters.AddWithValue("id", eventId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<(string Lang, string Title, string? Summary, string? Body, string? Action, bool Original)>();
        Event? head = null;
        while (await r.ReadAsync(ct))
        {
            head ??= new Event
            {
                EventId = r.GetInt64(0),
                SiteId = r.GetInt16(1),
                StartsOn = DateOnly.FromDateTime(r.GetDateTime(2)),
                EndsOn = r.IsDBNull(3) ? null : DateOnly.FromDateTime(r.GetDateTime(3)),
                Kind = r.GetString(4),
                ImagePath = ImageOf(Str(r, 5), Str(r, 6)),
                ActionUrl = SafeUrl(Str(r, 7)),
                SocialLinks = new Dictionary<string, string?>
                {
                    ["X"] = SafeUrl(Str(r, 8)), ["Instagram"] = SafeUrl(Str(r, 9)),
                    ["Facebook"] = SafeUrl(Str(r, 10)), ["TikTok"] = SafeUrl(Str(r, 11)),
                }.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!),
                Lang = "", Title = "", OriginalLang = "", TitlesByLang = new Dictionary<string, string>(),
            };
            rows.Add((r.GetString(12), r.GetString(13).Trim(), Str(r, 14), Str(r, 15), Str(r, 16), r.GetBoolean(17)));
        }
        if (head is null) return null;

        static int Find<T>(List<T> list, Predicate<T> match) => list.FindIndex(match);
        var oi = Find(rows, x => x.Original);
        if (oi < 0) oi = Find(rows, x => x.Lang == Languages.Default);
        var original = rows[Math.Max(oi, 0)];
        var ci = Find(rows, x => x.Lang == lang);
        var chosen = ci >= 0 ? rows[ci] : original;
        var titles = rows.Where(x => Languages.IsSupported(x.Lang)).GroupBy(x => x.Lang)
            .ToDictionary(g => g.Key, g => g.First().Title);
        return head with
        {
            Lang = chosen.Lang,
            Title = chosen.Title,
            SummaryHtml = chosen.Summary,
            BodyHtml = chosen.Body,
            ActionText = chosen.Action,
            OriginalLang = original.Lang,
            EnglishTitle = titles.GetValueOrDefault(Languages.Default),
            TitlesByLang = titles,
        };
    }

    public async Task<IReadOnlyList<EventSummary>> GetEventsAsync(int siteId, string lang, int limit = 500,
        CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            select e.event_id, e.site_id, e.event_date_start, e.event_date_end, coalesce(lower(e.object_category), 'event'),
                   e.event_media, e.event_media_content,
                   coalesce(l.el_lang, o.el_lang), coalesce(l.el_title, o.el_title),
                   coalesce(l.el_short_description, o.el_short_description), en.el_title
            from public.tevent e
            left join public.tevent_localized l
                   on l.event_id = e.event_id and l.el_lang = @lang and nullif(btrim(l.el_title), '') is not null
            left join lateral (
                select x.el_lang, x.el_title, x.el_short_description
                from public.tevent_localized x
                where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
                order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id
                limit 1) o on true
            left join public.tevent_localized en on en.event_id = e.event_id and en.el_lang = 'en'
            where {Visible} and e.event_date_start is not null
              and (@site = 0 or e.site_id = @site)
              and coalesce(l.el_title, o.el_title) is not null
            order by e.event_date_start desc, e.event_id desc
            limit @limit
            """);
        cmd.Parameters.AddWithValue("lang", lang);
        cmd.Parameters.AddWithValue("site", siteId);
        cmd.Parameters.AddWithValue("limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<EventSummary>();
        while (await r.ReadAsync(ct))
        {
            var title = r.GetString(8).Trim();
            list.Add(new EventSummary(
                r.GetInt64(0), r.GetInt16(1), r.GetString(7), title, Str(r, 9),
                ImageOf(Str(r, 5), Str(r, 6)),
                DateOnly.FromDateTime(r.GetDateTime(2)),
                r.IsDBNull(3) ? null : DateOnly.FromDateTime(r.GetDateTime(3)),
                r.GetString(4),
                EventSlugs.For(lang, title, Str(r, 10))));
        }
        return list;
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    /// <summary>event_media 'image' with a full Storage URL or a Storage path.</summary>
    internal static string? ImageOf(string? media, string? content) =>
        media is "image" or "i" && !string.IsNullOrWhiteSpace(content) ? content.Trim() : null;

    /// <summary>Only http(s) links are ever rendered.</summary>
    internal static string? SafeUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u.AbsoluteUri : null;
}
