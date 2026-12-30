using Npgsql;
using NpgsqlTypes;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Fans;

/// <summary>An event a member submitted from their account. State: "pending" (awaiting review), "live" or "offline".</summary>
public sealed record MemberEvent(long EventId, int SiteId, string Kind, string State, DateOnly? Start, DateOnly? End,
    string? Title, string? Summary, string? MediaUrl, DateTimeOffset CreatedAt)
{
    public string? Lang { get; init; }
    public string? Body { get; init; }
    public string? ActionText { get; init; }
    public string? ActionUrl { get; init; }
    public EventPlace? Place { get; init; }
}

/// <summary>What a member fills in. Kind is "event" (concert, show, party, festival) or "cultural".</summary>
public sealed class MemberEventForm
{
    public int SiteId { get; init; }
    public string Kind { get; init; } = MemberEventRules.Event;
    public DateOnly? Start { get; init; }
    public DateOnly? End { get; init; }
    public string Lang { get; init; } = Languages.Default;
    public string? Title { get; init; }
    public string? Summary { get; init; }
    public string? Body { get; init; }
    public string? ActionText { get; init; }
    public string? ActionUrl { get; init; }

    /// <summary>Required: a city and country, or online.</summary>
    public EventPlace? Place { get; init; }
    public byte[]? Image { get; init; }
    public bool RemoveImage { get; init; }
}

public enum MemberEventOutcome { Ok, Invalid, NotFound, NotAllowed, TooMany }

public static class MemberEventRules
{
    public const string Event = "event";
    public const string Cultural = "cultural";
    public const int MaxTitle = 200;
    public const int MaxSummary = 400;
    public const int MaxBody = 6000;
    public const int MaxActionText = 60;
    public const int MaxDaysAhead = 730;
    public const int MaxLengthDays = 90;
    public const int MaxPending = 10;
    public const int MaxImageBytes = 5 * 1024 * 1024;
}

public interface IMemberEventStore
{
    Task<IReadOnlyList<MemberEvent>> ListAsync(Guid memberId, CancellationToken ct = default);
    Task<MemberEvent?> GetAsync(Guid memberId, long eventId, CancellationToken ct = default);
    Task<(long? EventId, MemberEventOutcome Outcome)> SaveAsync(Guid memberId, long? eventId, MemberEventForm form,
        bool setImage, string? imageUrl, DateTimeOffset now, CancellationToken ct = default);
    Task<bool> WithdrawAsync(Guid memberId, long eventId, CancellationToken ct = default);
}

public sealed class NpgsqlMemberEventStore(NpgsqlDataSource db) : IMemberEventStore
{
    public async Task<IReadOnlyList<MemberEvent>> ListAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_member_event_list", P("p_member_id", memberId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<MemberEvent>();
        while (await r.ReadAsync(ct))
            list.Add(new MemberEvent(r.GetInt64(0), r.GetInt32(1), r.GetString(2), r.GetString(3), Date(r, 4), Date(r, 5),
                Str(r, 6), Str(r, 7), Str(r, 8), r.GetFieldValue<DateTimeOffset>(9)));
        return list;
    }

    public async Task<MemberEvent?> GetAsync(Guid memberId, long eventId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_member_event_item", P("p_member_id", memberId), P("p_event_id", eventId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var e = new MemberEvent(r.GetInt64(0), r.GetInt32(1), r.GetString(2), r.GetString(3), Date(r, 4), Date(r, 5),
            Str(r, 7), Str(r, 8), Str(r, 12), default)
        { Lang = Str(r, 6), Body = Str(r, 9), ActionText = Str(r, 10), ActionUrl = Str(r, 11) };
        await r.CloseAsync();
        return e with { Place = (await EventPlaces.ReadAsync(db, [eventId], ct)).GetValueOrDefault(eventId) };
    }

    public async Task<(long? EventId, MemberEventOutcome Outcome)> SaveAsync(Guid memberId, long? eventId, MemberEventForm f,
        bool setImage, string? imageUrl, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_member_event_place_save",
            P("p_member_id", memberId), P("p_event_id", NpgsqlDbType.Bigint, eventId), P("p_site_id", f.SiteId),
            P("p_kind", f.Kind), P("p_date_start", NpgsqlDbType.Date, f.Start), P("p_date_end", NpgsqlDbType.Date, f.End),
            P("p_lang", f.Lang), P("p_title", NpgsqlDbType.Text, f.Title), P("p_summary", NpgsqlDbType.Text, f.Summary),
            P("p_body", NpgsqlDbType.Text, f.Body), P("p_action_text", NpgsqlDbType.Text, f.ActionText),
            P("p_action_url", NpgsqlDbType.Text, f.ActionUrl), P("p_set_media", setImage),
            P("p_media_url", NpgsqlDbType.Text, imageUrl), P("p_is_online", f.Place?.IsOnline == true),
            P("p_venue", NpgsqlDbType.Text, f.Place?.Venue), P("p_address", NpgsqlDbType.Text, f.Place?.Address),
            P("p_city", NpgsqlDbType.Text, f.Place?.City), P("p_country_code", NpgsqlDbType.Text, f.Place?.CountryCode),
            P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, MemberEventOutcome.Invalid);
        long? id = r.IsDBNull(0) ? null : r.GetInt64(0);
        return (id, r.GetString(1) switch
        {
            "ok" => MemberEventOutcome.Ok,
            "not_found" => MemberEventOutcome.NotFound,
            "not_allowed" => MemberEventOutcome.NotAllowed,
            "too_many" => MemberEventOutcome.TooMany,
            _ => MemberEventOutcome.Invalid,
        });
    }

    public async Task<bool> WithdrawAsync(Guid memberId, long eventId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_member_event_withdraw", P("p_member_id", memberId), P("p_event_id", eventId));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateOnly? Date(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);
}

/// <summary>Checks a member's event, uploads its image (kreyolmusic/events/) and saves it for review.
/// Field names the problem: "title", "summary", "body", "date", "end", "place", "url", "image", "kind".</summary>
public sealed class MemberEventService(IMemberEventStore store, IArticleImageStore images, TimeProvider time)
{
    public async Task<(long? EventId, MemberEventOutcome Outcome, string? Field)> SaveAsync(Guid memberId, long? eventId,
        MemberEventForm form, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var title = form.Title?.Trim();
        var summary = form.Summary?.Trim();
        var field =
            form.Kind is not (MemberEventRules.Event or MemberEventRules.Cultural) ? "kind" :
            string.IsNullOrEmpty(title) || title.Length > MemberEventRules.MaxTitle ? "title" :
            string.IsNullOrEmpty(summary) || summary.Length > MemberEventRules.MaxSummary ? "summary" :
            form.Body?.Trim().Length > MemberEventRules.MaxBody ? "body" :
            form.Start is not { } s || s < today || s > today.AddDays(MemberEventRules.MaxDaysAhead) ? "date" :
            form.End is { } e && (e < s || e > s.AddDays(MemberEventRules.MaxLengthDays)) ? "end" :
            form.Place is not { } place || place.Venue?.Length > EventPlace.MaxVenue
                || place.Address?.Length > EventPlace.MaxAddress ? "place" :
            BadUrl(form.ActionUrl) || form.ActionText?.Trim().Length > MemberEventRules.MaxActionText ? "url" :
            !Languages.IsSupported(form.Lang) ? "title" : null;
        if (field is not null) return (null, MemberEventOutcome.Invalid, field);

        var setImage = form.RemoveImage;
        string? url = null;
        if (form.Image is { Length: > 0 } image)
        {
            if (image.Length > MemberEventRules.MaxImageBytes || StoreRules.SniffImage(image) is not { } type)
                return (null, MemberEventOutcome.Invalid, "image");
            try { url = images.PublicUrl(await images.UploadAsync(image, type, "events", ct)); setImage = true; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return (null, MemberEventOutcome.Invalid, "upload");
            }
        }
        var clean = new MemberEventForm
        {
            SiteId = form.SiteId, Kind = form.Kind, Start = form.Start, End = form.End, Lang = form.Lang, Title = title,
            Summary = summary, Body = form.Body?.Trim(), ActionText = form.ActionText?.Trim(), ActionUrl = form.ActionUrl?.Trim(),
            Place = form.Place,
        };
        var (id, outcome) = await store.SaveAsync(memberId, eventId, clean, setImage, url, time.GetUtcNow(), ct);
        return (id, outcome, outcome == MemberEventOutcome.Invalid ? "title" : null);
    }

    private static bool BadUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && (url.Trim().Length > 500
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"));
}
