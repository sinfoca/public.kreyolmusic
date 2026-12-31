using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using KreyolMusic.Core.Admin;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Links;

/// <summary>What a QR code opens. The first four have an id; a page has an address on this site; the app has neither.</summary>
public static class LinkKind
{
    public const string Event = "event", Contest = "contest", Playlist = "playlist", Business = "business", App = "app", Page = "page";
    public static readonly IReadOnlyList<string> All = [Event, Contest, Playlist, Business, App, Page];

    public static string Label(string kind) => kind switch
    {
        Event => "Event", Contest => "Contest", Playlist => "Playlist", Business => "Business", App => "Radio app", _ => "Other page",
    };
}

/// <summary>Where a code leads. Title is what the admin shows; it isn't read again when the event or playlist is renamed.</summary>
public sealed record LinkTarget(string Kind, long? TargetId, string? Path, string Title);

public sealed record ShortLink(string Code, LinkTarget Target, string? Place, DateTimeOffset CreatedAt, long Scans, long ScansLast30, DateOnly? LastDay);

public interface IShortLinkStore
{
    /// <summary>Where a code leads, or null. count: adds one scan.</summary>
    Task<LinkTarget?> OpenAsync(string code, bool count, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>Newest first. Empty when the caller isn't an owner.</summary>
    Task<IReadOnlyList<ShortLink>> ListAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default);
    Task<ShortLink?> GetAsync(Guid actorId, string code, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>Scans per day (UTC); days without any are left out.</summary>
    Task<IReadOnlyDictionary<DateOnly, long>> DaysAsync(Guid actorId, string code, DateOnly from, CancellationToken ct = default);
    /// <summary>"ok", "not_allowed", "taken" (isNew) or "not_found".</summary>
    Task<string> SaveAsync(Guid actorId, string code, bool isNew, LinkTarget target, string? place, DateTimeOffset now, CancellationToken ct = default);
    Task<string> DeleteAsync(Guid actorId, string code, CancellationToken ct = default);
}

/// <summary>Owners make short links for QR codes, change where they lead and delete them. Each change is in the admin log.</summary>
public sealed partial class ShortLinkService(IShortLinkStore links, IAdminStore admins, TimeProvider time)
{
    public const int CodeLength = 6;
    public const int MaxPlaceLength = 80;
    // Without 0/o, 1/l/i: people sometimes type the address under a code.
    private const string Letters = "abcdefghjkmnpqrstuvwxyz23456789";

    public static bool IsCode(string? code) => code is not null && Code().IsMatch(code);

    /// <summary>The new code, or null when the caller isn't an owner.</summary>
    public async Task<string?> CreateAsync(AdminUser owner, LinkTarget target, string? place, IPAddress? ip, CancellationToken ct = default)
    {
        for (var i = 0; i < 5; i++)
        {
            var code = RandomNumberGenerator.GetString(Letters, CodeLength);
            var outcome = await links.SaveAsync(owner.UserId, code, true, Cut(target), CleanPlace(place), time.GetUtcNow(), ct);
            if (outcome == "taken") continue;
            if (outcome != "ok") return null;
            await LogAsync(owner, "qr.create", code, target, ip, ct);
            return code;
        }
        throw new InvalidOperationException("No free short link was found.");
    }

    public async Task<bool> ChangeAsync(AdminUser owner, string code, LinkTarget target, string? place, IPAddress? ip, CancellationToken ct = default)
    {
        if (await links.SaveAsync(owner.UserId, code, false, Cut(target), CleanPlace(place), time.GetUtcNow(), ct) != "ok") return false;
        await LogAsync(owner, "qr.change", code, target, ip, ct);
        return true;
    }

    public async Task<bool> DeleteAsync(AdminUser owner, ShortLink link, IPAddress? ip, CancellationToken ct = default)
    {
        if (await links.DeleteAsync(owner.UserId, link.Code, ct) != "ok") return false;
        await LogAsync(owner, "qr.delete", link.Code, link.Target, ip, ct);
        return true;
    }

    private static LinkTarget Cut(LinkTarget t) => t.Title.Length <= 300 ? t : t with { Title = t.Title[..300] };

    private static string? CleanPlace(string? place)
    {
        place = place?.Trim();
        return string.IsNullOrEmpty(place) ? null : place.Length > MaxPlaceLength ? place[..MaxPlaceLength] : place;
    }

    private Task LogAsync(AdminUser owner, string action, string code, LinkTarget t, IPAddress? ip, CancellationToken ct) =>
        admins.LogAsync(owner.UserId, owner.Email, action, $"{code}: {t.Title} ({t.Kind}{(t.TargetId is { } id ? $":{id}" : "")})", ip, time.GetUtcNow(), ct);

    [GeneratedRegex("^[a-z0-9]{4,20}$")]
    private static partial Regex Code();
}

/// <summary>IShortLinkStore over fans.fn_public_short_link_* and fn_public_admin_short_link_* (database/fans/035_short_links.sql).</summary>
public sealed class NpgsqlShortLinkStore(NpgsqlDataSource db) : IShortLinkStore
{
    public async Task<LinkTarget?> OpenAsync(string code, bool count, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_short_link_open", P("p_code", code), P("p_count", count), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new LinkTarget(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetString(2), "") : null;
    }

    public Task<IReadOnlyList<ShortLink>> ListAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default) => ReadAsync(actorId, null, now, ct);

    public async Task<ShortLink?> GetAsync(Guid actorId, string code, DateTimeOffset now, CancellationToken ct = default) =>
        (await ReadAsync(actorId, code, now, ct)).FirstOrDefault();

    public async Task<IReadOnlyDictionary<DateOnly, long>> DaysAsync(Guid actorId, string code, DateOnly from, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_short_link_days", P("p_actor_id", actorId), P("p_code", code), P("p_from", from));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var days = new Dictionary<DateOnly, long>();
        while (await r.ReadAsync(ct)) days[r.GetFieldValue<DateOnly>(0)] = r.GetInt32(1);
        return days;
    }

    public async Task<string> SaveAsync(Guid actorId, string code, bool isNew, LinkTarget t, string? place, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_short_link_save", P("p_actor_id", actorId), P("p_code", code), P("p_new", isNew),
            P("p_kind", t.Kind), P("p_target_id", NpgsqlDbType.Bigint, t.TargetId), P("p_path", NpgsqlDbType.Text, t.Path), P("p_title", t.Title),
            P("p_place", NpgsqlDbType.Text, place), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string> DeleteAsync(Guid actorId, string code, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_short_link_delete", P("p_actor_id", actorId), P("p_code", code));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private async Task<IReadOnlyList<ShortLink>> ReadAsync(Guid actorId, string? code, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_short_link_list", P("p_actor_id", actorId), P("p_code", NpgsqlDbType.Text, code), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ShortLink>();
        while (await r.ReadAsync(ct))
            list.Add(new ShortLink(r.GetString(0),
                new LinkTarget(r.GetString(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4)),
                r.IsDBNull(5) ? null : r.GetString(5), r.GetFieldValue<DateTimeOffset>(6), r.GetInt64(7), r.GetInt64(8),
                r.IsDBNull(9) ? null : r.GetFieldValue<DateOnly>(9)));
        return list;
    }
}
