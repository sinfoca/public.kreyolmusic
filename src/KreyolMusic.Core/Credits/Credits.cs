using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Credits;

/// <summary>What credits pay for. Way, Media and Full are a month of a listing; the others are promotions.</summary>
public static class CreditService
{
    /// <summary>Each way to buy after the main one.</summary>
    public const string Way = "way";
    /// <summary>Photos and a video.</summary>
    public const string Media = "media";
    /// <summary>The most a listing costs a month, whatever it shows.</summary>
    public const string Full = "full";
    /// <summary>First in its category.</summary>
    public const string Featured = "featured";
    /// <summary>Top of the events page.</summary>
    public const string Event = "event";
    public const string Newsletter = "newsletter";
    public const string Home = "home";
    public static readonly IReadOnlyList<string> Promotions = [Featured, Newsletter, Home, Event];
}

public sealed record ServicePrice(string Code, int Credits, int? Days);
public sealed record CreditPack(int PackId, int UsdCents, int Credits);
public sealed record CreditOrder(Guid OrderId, int UsdCents, int Credits);

/// <summary>Credits that came in (Delta above 0) or went out. Kind: welcome, purchase, listing, promotion or admin.</summary>
public sealed record CreditEntry(int Delta, int Balance, string Kind, string? Service, string? Subject, DateTimeOffset At, string? Email = null);

/// <summary>A business and its credits. Waiting: it has something that shows only once there are enough credits.</summary>
public sealed record CreditListing(long StoreId, string Name, string Status, int Monthly, DateTimeOffset? PaidUntil, bool Waiting);

public sealed record Promotion(string Service, long TargetId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed record PromoteResult(string Outcome, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);

/// <summary>What visitors see of a business: its ways to buy, and whether its photos and video show.</summary>
public sealed record ShownListing(IReadOnlyList<string> Ways, bool Media);

public sealed record CreditReminder(Guid MemberId, string Email, string Lang, DateTimeOffset RenewsAt, int Needed, int Balance, long[] StoreIds);

public sealed record CreditSummary(bool Enabled, int Welcome, long Held, long SoldCents, long SoldCents30, long Spent30);

public interface ICreditStore
{
    /// <summary>False until an owner switches credits on: everything on a listing is then free.</summary>
    Task<bool> IsEnabledAsync(CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, ServicePrice>> PricesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CreditPack>> PacksAsync(CancellationToken ct = default);

    /// <summary>The fan's balance, welcome credits included; null while credits are off.</summary>
    Task<int?> BalanceAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<CreditEntry>> HistoryAsync(Guid memberId, int limit, CancellationToken ct = default);
    Task<IReadOnlyList<CreditListing>> ListingsAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);
    Task<ShownListing?> ShownAsync(long storeId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Pays for what a business just saved shows, if there are enough credits. Safe to repeat.</summary>
    Task SettleAsync(long storeId, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>The same for every business with something to pay. Returns how many failed.</summary>
    Task<int> SettleAllAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Outcome: ok, off, not_found, not_ready, unavailable, full or no_credits.</summary>
    Task<PromoteResult> PromoteAsync(Guid memberId, string service, long targetId, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>The businesses (or events) a promotion shows now.</summary>
    Task<IReadOnlyList<long>> PromotedAsync(string service, DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<Promotion>> PromotionsAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Null when the pack doesn't exist or credits are off.</summary>
    Task<CreditOrder?> OrderAsync(Guid memberId, int packId, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>ok, already, not_found, mismatch or no_member. Gives the credits once, however often it is called.</summary>
    Task<string> OrderPaidAsync(Guid orderId, int usdCents, string currency, string paymentRef, DateTimeOffset now, CancellationToken ct = default);

    Task<CreditReminder?> ClaimReminderAsync(DateTimeOffset now, CancellationToken ct = default);
    Task ReleaseReminderAsync(CreditReminder reminder, CancellationToken ct = default);

    /// <summary>JSON for the fan's data download.</summary>
    Task<string> ExportAsync(Guid memberId, CancellationToken ct = default);

    Task<CreditSummary> SummaryAsync(DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<CreditEntry>> LatestAsync(int limit, CancellationToken ct = default);
    Task<bool> SwitchAsync(Guid actorId, bool enabled, DateTimeOffset now, CancellationToken ct = default);
    Task<string> SetPriceAsync(Guid actorId, string code, int credits, CancellationToken ct = default);
    Task<string> SetPackAsync(Guid actorId, int packId, int usdCents, int credits, CancellationToken ct = default);
    /// <summary>ok, not_allowed, invalid, not_found or too_low.</summary>
    Task<string> AdjustAsync(Guid actorId, string email, int delta, string note, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>ICreditStore over fans.fn_public_credit_* (database/fans/030_credits.sql).</summary>
public sealed class NpgsqlCreditStore(NpgsqlDataSource db) : ICreditStore
{
    private static async Task<List<T>> ListAsync<T>(NpgsqlCommand command, Func<NpgsqlDataReader, T> read, CancellationToken ct)
    {
        await using var cmd = command;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<T>();
        while (await r.ReadAsync(ct)) list.Add(read(r));
        return list;
    }

    private static async Task<object?> ScalarAsync(NpgsqlCommand command, CancellationToken ct)
    {
        await using var cmd = command;
        return await cmd.ExecuteScalarAsync(ct);
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTimeOffset? At(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);

    public async Task<bool> IsEnabledAsync(CancellationToken ct = default) =>
        await ScalarAsync(Call(db, "fans.fn_public_credit_enabled"), ct) is true;

    public async Task<IReadOnlyDictionary<string, ServicePrice>> PricesAsync(CancellationToken ct = default) =>
        (await ListAsync(Call(db, "fans.fn_public_credit_service_list"),
            r => new ServicePrice(r.GetString(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2)), ct)).ToDictionary(s => s.Code);

    public async Task<IReadOnlyList<CreditPack>> PacksAsync(CancellationToken ct = default) =>
        await ListAsync(Call(db, "fans.fn_public_credit_pack_list"), r => new CreditPack(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), ct);

    public async Task<int?> BalanceAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default) =>
        await ScalarAsync(Call(db, "fans.fn_public_credit_balance", P("p_member_id", memberId), P("p_now", now)), ct) as int?;

    public async Task<IReadOnlyList<CreditEntry>> HistoryAsync(Guid memberId, int limit, CancellationToken ct = default) =>
        await ListAsync(Call(db, "fans.fn_public_credit_entry_list", P("p_member_id", memberId), P("p_limit", limit)),
            r => new CreditEntry(r.GetInt32(0), r.GetInt32(1), r.GetString(2), Str(r, 3), Str(r, 4), At(r, 5)!.Value), ct);

    public async Task<IReadOnlyList<CreditListing>> ListingsAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default) =>
        await ListAsync(Call(db, "fans.fn_public_credit_listing_list", P("p_member_id", memberId), P("p_now", now)),
            r => new CreditListing(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3), At(r, 4), r.GetBoolean(5)), ct);

    public async Task<ShownListing?> ShownAsync(long storeId, DateTimeOffset now, CancellationToken ct = default) =>
        (await ListAsync(Call(db, "fans.fn_public_credit_shown", P("p_store_id", storeId), P("p_now", now)),
            r => new ShownListing(r.GetFieldValue<string[]>(0), r.GetBoolean(1)), ct)).FirstOrDefault();

    public Task SettleAsync(long storeId, DateTimeOffset now, CancellationToken ct = default) =>
        ScalarAsync(Call(db, "fans.fn_public_credit_settle", P("p_store_id", storeId), P("p_now", now)), ct);

    public async Task<int> SettleAllAsync(DateTimeOffset now, CancellationToken ct = default) =>
        (int)(await ScalarAsync(Call(db, "fans.fn_public_credit_settle_all", P("p_member_id", NpgsqlDbType.Uuid, null), P("p_now", now)), ct))!;

    public async Task<PromoteResult> PromoteAsync(Guid memberId, string service, long targetId, DateTimeOffset now, CancellationToken ct = default) =>
        (await ListAsync(Call(db, "fans.fn_public_credit_promote", P("p_member_id", memberId), P("p_service", service),
            P("p_target_id", targetId), P("p_now", now)), r => new PromoteResult(r.GetString(0), At(r, 1), At(r, 2)), ct))[0];

    public async Task<IReadOnlyList<long>> PromotedAsync(string service, DateTimeOffset now, CancellationToken ct = default) =>
        await ListAsync(Call(db, "fans.fn_public_credit_promoted", P("p_service", service), P("p_now", now)), r => r.GetInt64(0), ct);

    public async Task<IReadOnlyList<Promotion>> PromotionsAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default) =>
        await ListAsync(Call(db, "fans.fn_public_credit_promotion_list", P("p_member_id", memberId), P("p_now", now)),
            r => new Promotion(r.GetString(0), r.GetInt64(1), At(r, 2)!.Value, At(r, 3)!.Value), ct);

    public async Task<CreditOrder?> OrderAsync(Guid memberId, int packId, DateTimeOffset now, CancellationToken ct = default) =>
        (await ListAsync(Call(db, "fans.fn_public_credit_order_add", P("p_member_id", memberId), P("p_pack_id", packId), P("p_now", now)),
            r => new CreditOrder(r.GetGuid(0), r.GetInt32(1), r.GetInt32(2)), ct)).FirstOrDefault();

    public async Task<string> OrderPaidAsync(Guid orderId, int usdCents, string currency, string paymentRef, DateTimeOffset now, CancellationToken ct = default) =>
        (string)(await ScalarAsync(Call(db, "fans.fn_public_credit_order_paid", P("p_order_id", orderId), P("p_usd_cents", usdCents),
            P("p_currency", currency), P("p_payment_ref", paymentRef), P("p_now", now)), ct))!;

    public async Task<CreditReminder?> ClaimReminderAsync(DateTimeOffset now, CancellationToken ct = default) =>
        (await ListAsync(Call(db, "fans.fn_public_credit_reminder_claim", P("p_now", now)),
            r => new CreditReminder(r.GetGuid(0), r.GetString(1), r.GetString(2), At(r, 3)!.Value, r.GetInt32(4), r.GetInt32(5),
                r.GetFieldValue<long[]>(6)), ct)).FirstOrDefault();

    public Task ReleaseReminderAsync(CreditReminder reminder, CancellationToken ct = default) =>
        ScalarAsync(Call(db, "fans.fn_public_credit_reminder_release",
            P("p_store_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint, reminder.StoreIds)), ct);

    public async Task<string> ExportAsync(Guid memberId, CancellationToken ct = default) =>
        (string)(await ScalarAsync(Call(db, "fans.fn_public_credit_export", P("p_member_id", memberId)), ct))!;

    public async Task<CreditSummary> SummaryAsync(DateTimeOffset now, CancellationToken ct = default) =>
        (await ListAsync(Call(db, "fans.fn_public_credit_admin_summary", P("p_now", now)),
            r => new CreditSummary(r.GetBoolean(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5)), ct))[0];

    public async Task<IReadOnlyList<CreditEntry>> LatestAsync(int limit, CancellationToken ct = default) =>
        await ListAsync(Call(db, "fans.fn_public_credit_admin_entry_list", P("p_limit", limit)),
            r => new CreditEntry(r.GetInt32(1), r.GetInt32(2), r.GetString(3), Str(r, 4), Str(r, 5), At(r, 6)!.Value, r.GetString(0)), ct);

    public async Task<bool> SwitchAsync(Guid actorId, bool enabled, DateTimeOffset now, CancellationToken ct = default) =>
        await ScalarAsync(Call(db, "fans.fn_public_credit_admin_switch", P("p_actor_id", actorId), P("p_enabled", enabled), P("p_now", now)), ct) is true;

    public async Task<string> SetPriceAsync(Guid actorId, string code, int credits, CancellationToken ct = default) =>
        (string)(await ScalarAsync(Call(db, "fans.fn_public_credit_admin_price", P("p_actor_id", actorId), P("p_code", code), P("p_credits", credits)), ct))!;

    public async Task<string> SetPackAsync(Guid actorId, int packId, int usdCents, int credits, CancellationToken ct = default) =>
        (string)(await ScalarAsync(Call(db, "fans.fn_public_credit_admin_pack", P("p_actor_id", actorId), P("p_pack_id", packId),
            P("p_usd_cents", usdCents), P("p_credits", credits)), ct))!;

    public async Task<string> AdjustAsync(Guid actorId, string email, int delta, string note, DateTimeOffset now, CancellationToken ct = default) =>
        (string)(await ScalarAsync(Call(db, "fans.fn_public_credit_admin_adjust", P("p_actor_id", actorId), P("p_email", email),
            P("p_delta", delta), P("p_note", note), P("p_now", now)), ct))!;
}
