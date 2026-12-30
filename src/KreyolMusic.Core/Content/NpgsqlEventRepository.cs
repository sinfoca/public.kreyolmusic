using Npgsql;
using KreyolMusic.Core.Routing;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Content;

public interface IEventRepository
{
    Task<Event?> GetEventAsync(long eventId, string lang, CancellationToken ct = default);

    /// <summary>All published events of a culture (siteId &gt; 0) or of every culture (0).</summary>
    Task<IReadOnlyList<EventSummary>> GetEventsAsync(int siteId, string lang, int limit = 500, CancellationToken ct = default);

    /// <summary>A show's published events (object_category 'show', object_category_id = the show), newest first.</summary>
    Task<IReadOnlyList<EventSummary>> GetShowEventsAsync(int showId, string lang, CancellationToken ct = default);

    /// <summary>Published events whose title or summary contains the search text: upcoming first, then the most recent.</summary>
    Task<IReadOnlyList<EventSummary>> SearchEventsAsync(string lang, string search, DateOnly today, int limit,
        CancellationToken ct = default);
}

/// <summary>Reads tevent / tevent_localized. An event is public when review_status is 'published'
/// and event_status is 'ac' or 'published' (any case); 'deleted' and pending rows never show.</summary>
public sealed class NpgsqlEventRepository(NpgsqlDataSource db) : IEventRepository
{
    public async Task<Event?> GetEventAsync(long eventId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_event_item", P("p_event_id", eventId));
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
        await r.CloseAsync();
        var places = await EventPlaces.ReadAsync(db, [eventId], ct);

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
            Place = places.GetValueOrDefault(eventId),
        };
    }

    public async Task<IReadOnlyList<EventSummary>> GetEventsAsync(int siteId, string lang, int limit = 500,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_event_list",
            P("p_site_id", siteId), P("p_lang", lang), P("p_limit", limit));
        return await ReadSummariesAsync(cmd, lang, ct);
    }

    public async Task<IReadOnlyList<EventSummary>> GetShowEventsAsync(int showId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_show_event_list", P("p_show_id", showId), P("p_lang", lang));
        return await ReadSummariesAsync(cmd, lang, ct);
    }

    public async Task<IReadOnlyList<EventSummary>> SearchEventsAsync(string lang, string search, DateOnly today, int limit,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_event_search", P("p_lang", lang),
            P("p_pattern", NewsTaxonomy.LikePattern(search)), P("p_today", today), P("p_limit", limit));
        return await ReadSummariesAsync(cmd, lang, ct);
    }

    private async Task<IReadOnlyList<EventSummary>> ReadSummariesAsync(NpgsqlCommand cmd, string lang,
        CancellationToken ct)
    {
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
        await r.CloseAsync();
        var places = await EventPlaces.ReadAsync(db, list.Select(e => e.EventId), ct);
        return places.Count == 0 ? list : list.ConvertAll(e => e with { Place = places.GetValueOrDefault(e.EventId) });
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
