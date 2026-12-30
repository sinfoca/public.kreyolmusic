using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Fans;

/// <summary>How many fans are going to an event, and the signed-in fan's own answer.</summary>
public sealed record GoingState(long Count, bool Going, bool Remind);

/// <summary>An event a fan said they are going to. IsLive: it can be opened on the site.</summary>
public sealed record GoingEvent(long EventId, string? Title, DateOnly Start, DateOnly? End, bool Remind, bool IsLive,
    DateTimeOffset Since)
{
    public DateOnly LastDay => End is { } e && e > Start ? e : Start;
}

/// <summary>A reminder to send now: the event starts tomorrow where the fan lives.</summary>
public sealed record EventReminder(long EventId, Guid MemberId, string Email, string Lang);

public interface IEventGoingStore
{
    Task<GoingState> GetStateAsync(Guid? memberId, long eventId, CancellationToken ct = default);

    /// <summary>False when nothing could be done: an unfinished profile, or an event that is over or not published.</summary>
    Task<bool> SetAsync(Guid memberId, long eventId, bool going, bool remind, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Every event the fan said they are going to, past ones included, soonest first.</summary>
    Task<IReadOnlyList<GoingEvent>> MineAsync(Guid memberId, string lang, CancellationToken ct = default);

    /// <summary>Takes the next due reminder and marks it sent, so no other copy of the site sends it too. Null when none is due.</summary>
    Task<EventReminder?> ClaimReminderAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Puts back a reminder that could not be sent, for the next round.</summary>
    Task ReleaseReminderAsync(EventReminder reminder, CancellationToken ct = default);
}

/// <summary>IEventGoingStore over fans.fn_public_event_going_* and _reminder_* (database/fans/024_event_place_going.sql).</summary>
public sealed class NpgsqlEventGoingStore(NpgsqlDataSource db) : IEventGoingStore
{
    public async Task<GoingState> GetStateAsync(Guid? memberId, long eventId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_event_going_state",
            P("p_member_id", NpgsqlDbType.Uuid, memberId), P("p_event_id", eventId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new GoingState(r.GetInt64(0), r.GetBoolean(1), r.GetBoolean(2)) : new GoingState(0, false, false);
    }

    public async Task<bool> SetAsync(Guid memberId, long eventId, bool going, bool remind, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_event_going_set", P("p_member_id", memberId), P("p_event_id", eventId),
            P("p_going", going), P("p_remind", remind), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyList<GoingEvent>> MineAsync(Guid memberId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_event_going_mine", P("p_member_id", memberId), P("p_lang", lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<GoingEvent>();
        while (await r.ReadAsync(ct))
        {
            if (r.IsDBNull(2)) continue; // an event without a date never shows on the site
            list.Add(new GoingEvent(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetFieldValue<DateOnly>(2),
                r.IsDBNull(3) ? null : r.GetFieldValue<DateOnly>(3), r.GetBoolean(4), r.GetBoolean(5),
                r.GetFieldValue<DateTimeOffset>(6)));
        }
        return list;
    }

    public async Task<EventReminder?> ClaimReminderAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_event_reminder_claim", P("p_now", now), P("p_limit", 1));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new EventReminder(r.GetInt64(0), r.GetGuid(1), r.GetString(2), r.GetString(3)) : null;
    }

    public async Task ReleaseReminderAsync(EventReminder reminder, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_event_reminder_release",
            P("p_event_id", reminder.EventId), P("p_member_id", reminder.MemberId));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
