using System.Net;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Alerts;

/// <summary>The emails a fan can ask for.</summary>
public static class EmailList
{
    /// <summary>What is new from the artists and cultures they follow, once a day at most.</summary>
    public const string Alerts = "alerts";
    public const string Weekly = "weekly";
    /// <summary>Another fan replied to them, once a day at most.</summary>
    public const string Replies = "replies";
    public const string All = "all";
    public static bool IsValid(string? list) => list is Alerts or Weekly or Replies;
}

public static class NewKind
{
    public const string Song = "song";
    public const string Event = "event";
    public const string News = "news";
}

/// <summary>Something that became public on the site. ItemId is the release for songs. Via: the artist or culture the fan
/// follows that it is there for. Total: how many of its kind there are, these included.</summary>
public sealed record NewItem(string Kind, long ItemId, string Title, string? EnglishTitle, string? ImagePath, string? Artists,
    string? SongTitle, int? SongNumber, int SongCount, DateOnly? Start, DateOnly? End, string? Via, bool ViaArtist,
    DateTimeOffset SeenAt, int Total)
{
    public string Path(string lang) => Kind switch
    {
        NewKind.Song => SiteUrls.Release(lang, ItemId, Music.SlugFor(Title, "release"), SongCount == 1 ? SongNumber : null),
        NewKind.Event => SiteUrls.Event(lang, ItemId, EventSlugs.For(lang, Title, EnglishTitle)),
        _ => SiteUrls.Article(lang, ItemId, ArticleAssembler.SlugFor(lang, Title, EnglishTitle)),
    };
}

/// <summary>RepliesAnswered: the fan already said yes or no to emails about replies, so they aren't asked again.</summary>
public sealed record EmailPreferences(bool Alerts, bool Weekly, bool Replies = false, bool RepliesAnswered = false)
{
    public static readonly EmailPreferences None = new(false, false);
    public bool Any => Alerts || Weekly || Replies;
    public bool IsOn(string list) => list switch { EmailList.Alerts => Alerts, EmailList.Weekly => Weekly, _ => Replies };
}

/// <summary>A fan whose email is due now. Since: where to start looking for what is new.</summary>
public sealed record DueEmail(string List, Guid MemberId, string Email, string Lang, Guid Key, DateTimeOffset Since,
    DateTimeOffset? CheckedBefore);

public sealed record EmailSettings(bool Enabled, string? MailingAddress, int DailyCap, DateTimeOffset? LastRunAt,
    string? LastError, DateTimeOffset? LastErrorAt, int AlertsFans, int WeeklyFans, int SentToday, int SentWeek, int RepliesFans = 0)
{
    /// <summary>Fans can only be asked, and written to, once an owner gave the mailing address the law requires.</summary>
    public bool IsOpen => Enabled && !string.IsNullOrWhiteSpace(MailingAddress);
}

public interface IAlertStore
{
    /// <summary>Notes what became public since the last look, and returns how many things did.</summary>
    Task<int> ScanAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>New songs, events and stories from what the fan follows, or from the whole site without a fan.
    /// skipOlderThanFollow leaves out what was there before the fan followed.</summary>
    Task<IReadOnlyList<NewItem>> ListNewAsync(Guid? memberId, string lang, DateTimeOffset since, DateTimeOffset now, int perKind,
        bool skipOlderThanFollow, CancellationToken ct = default);

    Task<EmailPreferences> GetPreferencesAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>Turns an email on or off and keeps the proof (what the fan was shown, where and when). False for a member who isn't active.</summary>
    Task<bool> SetPreferenceAsync(Guid memberId, string list, bool on, string? wording, string source, IPAddress? ip,
        DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Null when the key is unknown, for example because the account was deleted.</summary>
    Task<EmailPreferences?> GetPreferencesByKeyAsync(Guid key, CancellationToken ct = default);
    Task<bool> UnsubscribeAsync(Guid key, string list, IPAddress? ip, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>JSON for the fan's data download.</summary>
    Task<string> ExportAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>Takes the next fan whose email is due, so no other copy of the site writes to them too. Null when none is.</summary>
    Task<DueEmail?> ClaimAsync(string list, DateTimeOffset now, CancellationToken ct = default);
    Task ReleaseAsync(DueEmail due, CancellationToken ct = default);
    Task CountSentAsync(string list, DateTimeOffset now, CancellationToken ct = default);

    Task<EmailSettings> GetSettingsAsync(DateTimeOffset now, CancellationToken ct = default);
    /// <summary>"ok", "not_allowed" or "invalid".</summary>
    Task<string> SaveSettingsAsync(Guid actorId, bool enabled, string? mailingAddress, int dailyCap, DateTimeOffset now, CancellationToken ct = default);
    Task NoteErrorAsync(string? error, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>IAlertStore over fans.fn_public_alert_* and fn_public_email_* (database/fans/029_alerts.sql and 041_fan_connections.sql).</summary>
public sealed class NpgsqlAlertStore(NpgsqlDataSource db) : IAlertStore
{
    public async Task<int> ScanAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_alert_scan", P("p_now", now));
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<NewItem>> ListNewAsync(Guid? memberId, string lang, DateTimeOffset since, DateTimeOffset now,
        int perKind, bool skipOlderThanFollow, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_alert_list", P("p_member_id", NpgsqlDbType.Uuid, memberId), P("p_lang", lang),
            P("p_since", since), P("p_now", now), P("p_per_kind", perKind), P("p_skip_older_than_follow", skipOlderThanFollow));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<NewItem>();
        while (await r.ReadAsync(ct))
        {
            string? Str(int i) => r.IsDBNull(i) ? null : r.GetString(i);
            DateOnly? Day(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);
            list.Add(new NewItem(r.GetString(0), r.GetInt64(1), r.GetString(2), Str(3), Str(4), Str(5), Str(6),
                r.IsDBNull(7) ? null : r.GetInt32(7), r.GetInt32(8), Day(9), Day(10), Str(11), r.GetBoolean(12),
                r.GetFieldValue<DateTimeOffset>(13), r.GetInt32(14)));
        }
        return list;
    }

    public async Task<EmailPreferences> GetPreferencesAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_pref_get", P("p_member_id", memberId));
        return await ReadPreferencesAsync(cmd, ct) ?? EmailPreferences.None;
    }

    public async Task<bool> SetPreferenceAsync(Guid memberId, string list, bool on, string? wording, string source, IPAddress? ip,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_pref_set", P("p_member_id", memberId), P("p_list", list), P("p_on", on),
            P("p_wording", NpgsqlDbType.Text, wording), P("p_source", source), P("p_ip", NpgsqlDbType.Inet, ip), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<EmailPreferences?> GetPreferencesByKeyAsync(Guid key, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_pref_by_key", P("p_key", key));
        return await ReadPreferencesAsync(cmd, ct);
    }

    public async Task<bool> UnsubscribeAsync(Guid key, string list, IPAddress? ip, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_unsubscribe", P("p_key", key), P("p_list", list),
            P("p_ip", NpgsqlDbType.Inet, ip), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<string> ExportAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_pref_export", P("p_member_id", memberId));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<DueEmail?> ClaimAsync(string list, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_claim", P("p_list", list), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new DueEmail(list, r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5))
            : null;
    }

    public async Task ReleaseAsync(DueEmail due, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_release", P("p_list", due.List), P("p_member_id", due.MemberId),
            P("p_checked_before", NpgsqlDbType.TimestampTz, due.CheckedBefore));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task CountSentAsync(string list, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_sent_add", P("p_list", list), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<EmailSettings> GetSettingsAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_setting_get", P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return new EmailSettings(false, null, 0, null, null, null, 0, 0, 0, 0);
        DateTimeOffset? At(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
        return new EmailSettings(r.GetBoolean(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetInt32(2), At(3),
            r.IsDBNull(4) ? null : r.GetString(4), At(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10));
    }

    public async Task<string> SaveSettingsAsync(Guid actorId, bool enabled, string? mailingAddress, int dailyCap, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_setting_save", P("p_actor_id", actorId), P("p_enabled", enabled),
            P("p_mailing_address", NpgsqlDbType.Text, mailingAddress), P("p_daily_cap", dailyCap), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task NoteErrorAsync(string? error, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_email_error_note", P("p_error", NpgsqlDbType.Text, error), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<EmailPreferences?> ReadPreferencesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new EmailPreferences(r.GetBoolean(0), r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3)) : null;
    }
}
