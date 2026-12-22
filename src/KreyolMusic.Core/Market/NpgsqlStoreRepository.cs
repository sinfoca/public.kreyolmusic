using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Market;

/// <summary>IStoreRepository over the fans.fn_public_market_* functions (database/fans/004_market.sql).</summary>
public sealed class NpgsqlStoreRepository(NpgsqlDataSource db) : IStoreRepository
{
    public async Task<IReadOnlyList<StoreCard>> ListAsync(int? siteId, DateTimeOffset now, int limit, int offset,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_list", P("p_site_id", NpgsqlDbType.Integer, siteId),
            P("p_now", now), P("p_limit", limit), P("p_offset", offset));
        return await CardsAsync(cmd, ct);
    }

    public async Task<StoreCard?> FeaturedAsync(int? siteId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_featured", P("p_site_id", NpgsqlDbType.Integer, siteId),
            P("p_now", now));
        return (await CardsAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<Store?> GetAsync(long storeId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_item", P("p_store_id", storeId), P("p_now", now));
        return (await StoresAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<Store>> MineAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_mine", P("p_member_id", memberId), P("p_now", now));
        return await StoresAsync(cmd, ct);
    }

    public async Task<StoreLogo?> LogoAsync(long storeId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_logo", P("p_store_id", storeId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new StoreLogo((byte[])r[0], r.GetString(1), r.GetFieldValue<DateTimeOffset>(2));
    }

    public async Task<long?> SaveAsync(long? storeId, Guid memberId, StoreInput i, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_save", P("p_store_id", NpgsqlDbType.Bigint, storeId),
            P("p_member_id", memberId), P("p_site_id", i.SiteId), P("p_name", i.Name),
            P("p_tagline", NpgsqlDbType.Text, i.Tagline), P("p_description", NpgsqlDbType.Text, i.Description),
            P("p_shop_url", i.ShopUrl), P("p_logo", NpgsqlDbType.Bytea, i.Logo), P("p_logo_type", NpgsqlDbType.Text, i.LogoType),
            P("p_remove_logo", i.RemoveLogo), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is long id ? id : null;
    }

    public async Task<string?> VisitAsync(long storeId, string lang, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_visit", P("p_store_id", storeId), P("p_lang", lang), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<IReadOnlyList<StoreModerationItem>> ListForModerationAsync(string status, DateTimeOffset now, int limit,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_moderation_list", P("p_status", status), P("p_now", now), P("p_limit", limit));
        var list = new List<StoreModerationItem>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new StoreModerationItem(r.GetInt64(0), r.GetInt32(1), r.GetString(2), Str(r, 3), r.GetString(4), r.GetBoolean(5),
                r.GetString(6), r.GetFieldValue<DateTimeOffset>(7), Time(r, 8), Time(r, 9), r.GetBoolean(10), r.GetInt64(11),
                Str(r, 12), r.GetString(13)));
        return list;
    }

    public async Task<bool> SetStatusAsync(long storeId, string status, Guid moderatorId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_status_set", P("p_store_id", storeId), P("p_status", status),
            P("p_moderator_id", moderatorId), P("p_now", now));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task<IReadOnlyList<StoreCard>> CardsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var list = new List<StoreCard>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new StoreCard(r.GetInt64(0), r.GetInt32(1), r.GetString(2), Str(r, 3), r.GetBoolean(4), r.GetFieldValue<DateTimeOffset>(5)));
        return list;
    }

    private static async Task<IReadOnlyList<Store>> StoresAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var list = new List<Store>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Store
            {
                StoreId = r.GetInt64(0), MemberId = r.GetGuid(1), SiteId = r.GetInt32(2), Name = r.GetString(3),
                Tagline = Str(r, 4), Description = Str(r, 5), ShopUrl = r.GetString(6), HasLogo = r.GetBoolean(7),
                Status = r.GetString(8), MonthlyPriceCents = r.GetInt32(9), CreatedAt = r.GetFieldValue<DateTimeOffset>(10),
                UpdatedAt = r.GetFieldValue<DateTimeOffset>(11), ApprovedAt = Time(r, 12), TrialEndsAt = Time(r, 13),
                PaidUntil = Time(r, 14), IsListed = r.GetBoolean(15), ClickCount = r.GetInt64(16),
            });
        return list;
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTimeOffset? Time(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
}
