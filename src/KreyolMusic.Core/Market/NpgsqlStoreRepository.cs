using KreyolMusic.Core.Content;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Market;

/// <summary>IStoreRepository over the fans.fn_public_market_* functions (database/fans/004_market.sql, 006_business.sql,
/// 021_ways_to_buy.sql, 038_business_trust.sql).</summary>
public sealed class NpgsqlStoreRepository(NpgsqlDataSource db) : IStoreRepository
{
    public async Task<StorePage> SearchAsync(BusinessQuery q, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_search", P("p_site_id", NpgsqlDbType.Integer, q.SiteId),
            P("p_category_id", NpgsqlDbType.Integer, q.CategoryId), P("p_subcategory_id", NpgsqlDbType.Integer, q.SubcategoryId),
            P("p_country_code", NpgsqlDbType.Text, q.CountryCode), P("p_city", NpgsqlDbType.Text, q.City),
            P("p_way", NpgsqlDbType.Text, q.Way), P("p_pattern", NewsTaxonomy.LikePattern(q.Search)),
            P("p_verified", q.Verified), P("p_rated", q.BestRated), P("p_now", now), P("p_limit", q.Limit), P("p_offset", q.Offset));
        var (items, total) = await CardsAsync(cmd, ct);
        return new StorePage(items, total);
    }

    public async Task<IReadOnlyList<BusinessCity>> CitiesAsync(string countryCode, int? siteId, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_city_list", P("p_country_code", countryCode),
            P("p_site_id", NpgsqlDbType.Integer, siteId), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<BusinessCity>();
        while (await r.ReadAsync(ct)) list.Add(new BusinessCity(r.GetString(0), r.GetInt64(1)));
        return list;
    }

    public async Task<GeoPoint?> LocationAsync(long storeId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_location", P("p_store_id", storeId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new GeoPoint(r.GetDouble(0), r.GetDouble(1)) : null;
    }

    public async Task<bool> SetPinAsync(long storeId, Guid memberId, GeoPoint? point, bool placed, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_set_pin", P("p_store_id", storeId),
            P("p_member_id", memberId), P("p_latitude", NpgsqlDbType.Double, point?.Latitude),
            P("p_longitude", NpgsqlDbType.Double, point?.Longitude), P("p_placed", placed));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyList<BusinessPin>> MapAsync(BusinessQuery q, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_map_way", P("p_site_id", NpgsqlDbType.Integer, q.SiteId),
            P("p_category_id", NpgsqlDbType.Integer, q.CategoryId), P("p_subcategory_id", NpgsqlDbType.Integer, q.SubcategoryId),
            P("p_country_code", NpgsqlDbType.Text, q.CountryCode), P("p_city", NpgsqlDbType.Text, q.City),
            P("p_way", NpgsqlDbType.Text, q.Way), P("p_pattern", NewsTaxonomy.LikePattern(q.Search)), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<BusinessPin>();
        while (await r.ReadAsync(ct))
            list.Add(new BusinessPin(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2),
                r.IsDBNull(3) ? null : r.GetInt32(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), r.GetDouble(6), r.GetDouble(7)));
        return list;
    }

    public async Task<string?> CompanyAsync(long storeId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_company", P("p_store_id", storeId));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<StoreCard?> FeaturedAsync(int? siteId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_featured", P("p_site_id", NpgsqlDbType.Integer, siteId),
            P("p_now", now));
        return (await CardsAsync(cmd, ct)).Items.FirstOrDefault();
    }

    public async Task<Store?> GetAsync(long storeId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_detail", P("p_store_id", storeId), P("p_now", now));
        return (await StoresAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<Store>> MineAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_mine_detail", P("p_member_id", memberId), P("p_now", now));
        return await StoresAsync(cmd, ct);
    }

    public async Task<StoreLogo?> LogoAsync(long storeId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_store_logo", P("p_store_id", storeId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new StoreLogo((byte[])r[0], r.GetString(1), r.GetFieldValue<DateTimeOffset>(2));
    }

    public async Task<IReadOnlyList<BusinessCategory>> CategoriesAsync(CancellationToken ct = default)
    {
        var subs = new List<BusinessSubcategory>();
        await using (var cmd = Call(db, "fans.fn_public_market_subcategory_list"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                subs.Add(new BusinessSubcategory(r.GetInt32(0), r.GetInt32(1), r.GetString(2), Names(r.GetString(3))));
        var list = new List<BusinessCategory>();
        await using (var cmd = Call(db, "fans.fn_public_market_category_list"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var id = r.GetInt32(0);
                list.Add(new BusinessCategory(id, r.GetString(1), Names(r.GetString(2)),
                    r.GetFieldValue<string[]>(3).Where(BusinessField.IsValid).ToArray(),
                    subs.Where(x => x.CategoryId == id).ToArray()));
            }
        return list;
    }

    public async Task<long?> SaveAsync(long? storeId, Guid memberId, StoreInput i, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_save_ways", P("p_store_id", NpgsqlDbType.Bigint, storeId),
            P("p_member_id", memberId), P("p_site_id", i.SiteId), P("p_category_id", i.CategoryId),
            P("p_subcategory_id", NpgsqlDbType.Integer, i.SubcategoryId), P("p_name", i.Name),
            P("p_tagline", NpgsqlDbType.Text, i.Tagline), P("p_description", NpgsqlDbType.Text, i.Description),
            P("p_country_code", NpgsqlDbType.Text, i.CountryCode), P("p_city", NpgsqlDbType.Text, i.City),
            P("p_address", NpgsqlDbType.Text, i.Address), P("p_shop_url", NpgsqlDbType.Text, i.ShopUrl),
            P("p_phone", NpgsqlDbType.Text, i.Phone), P("p_whatsapp", NpgsqlDbType.Text, i.Whatsapp),
            P("p_email", NpgsqlDbType.Text, i.Email), P("p_booking_url", NpgsqlDbType.Text, i.BookingUrl),
            P("p_menu_url", NpgsqlDbType.Text, i.MenuUrl), P("p_video_url", NpgsqlDbType.Text, i.VideoUrl),
            P("p_logo", NpgsqlDbType.Bytea, i.Logo), P("p_logo_type", NpgsqlDbType.Text, i.LogoType),
            P("p_remove_logo", i.RemoveLogo), P("p_ways", NpgsqlDbType.Array | NpgsqlDbType.Text, i.Ways.ToArray()), P("p_main_way", i.MainWay),
            P("p_visit_mode", NpgsqlDbType.Text, i.VisitMode), P("p_worldwide", i.Worldwide),
            P("p_serves", NpgsqlDbType.Array | NpgsqlDbType.Text, i.Serves.ToArray()),
            P("p_app_store_url", NpgsqlDbType.Text, i.AppStoreUrl), P("p_google_play_url", NpgsqlDbType.Text, i.GooglePlayUrl),
            P("p_delivery_url", NpgsqlDbType.Text, i.DeliveryUrl), P("p_delivery_url2", NpgsqlDbType.Text, i.DeliveryUrl2),
            P("p_remote_url", NpgsqlDbType.Text, i.RemoteUrl), P("p_instagram_url", NpgsqlDbType.Text, i.InstagramUrl),
            P("p_facebook_url", NpgsqlDbType.Text, i.FacebookUrl), P("p_hours", NpgsqlDbType.Text, i.Hours), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is long id ? id : null;
    }

    public async Task<string?> GoAsync(long storeId, string field, string lang, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_open", P("p_store_id", storeId), P("p_action", field),
            P("p_lang", lang), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<IReadOnlyList<StorePhoto>> PhotosAsync(long storeId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_photo_list", P("p_store_id", storeId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<StorePhoto>();
        while (await r.ReadAsync(ct)) list.Add(new StorePhoto(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1)));
        return list;
    }

    public async Task<StoreLogo?> PhotoImageAsync(long photoId, Guid? memberId, bool any, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_photo_image", P("p_photo_id", photoId),
            P("p_member_id", NpgsqlDbType.Uuid, memberId), P("p_any", any), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new StoreLogo((byte[])r[0], r.GetString(1), r.GetFieldValue<DateTimeOffset>(2));
    }

    public async Task<long?> AddPhotoAsync(long storeId, Guid memberId, byte[] image, string imageType, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_photo_add", P("p_store_id", storeId), P("p_member_id", memberId),
            P("p_image", image), P("p_image_type", imageType), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is long id ? id : null;
    }

    public async Task<bool> DeletePhotoAsync(long photoId, Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_photo_delete", P("p_photo_id", photoId), P("p_member_id", memberId));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyList<StoreModerationItem>> ListForModerationAsync(string status, DateTimeOffset now, int limit,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_business_moderation_list", P("p_status", status), P("p_now", now), P("p_limit", limit));
        var list = new List<StoreModerationItem>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new StoreModerationItem(r.GetInt64(0), r.GetInt32(1), r.GetString(2), Str(r, 3), Str(r, 4), r.GetBoolean(5),
                r.GetString(6), r.GetFieldValue<DateTimeOffset>(7), Time(r, 8), Time(r, 9), r.GetBoolean(10), r.GetInt64(11),
                Str(r, 12), r.GetString(13), Int(r, 14), Int(r, 15), Str(r, 16), Str(r, 17), r.GetInt32(18)));
        return list;
    }

    public async Task<bool> SetStatusAsync(long storeId, string status, Guid moderatorId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_market_status_set", P("p_store_id", storeId), P("p_status", status),
            P("p_moderator_id", moderatorId), P("p_now", now));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task<(IReadOnlyList<StoreCard> Items, long Total)> CardsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var list = new List<StoreCard>();
        long total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var card = new StoreCard(r.GetInt64(0), r.GetInt32(1), r.GetString(2), Str(r, 3), r.GetBoolean(4), r.GetFieldValue<DateTimeOffset>(5),
                Int(r, 6), Int(r, 7), Str(r, 8), Str(r, 9));
            // The partner banner's function doesn't return the ways to buy.
            if (r.FieldCount > 11)
                card = card with
                {
                    Ways = InOrder(r.GetFieldValue<string[]>(11)), MainWay = r.GetString(12), VisitMode = Str(r, 13),
                    Worldwide = r.GetBoolean(14), Serves = r.GetFieldValue<string[]>(15), MainLink = Str(r, 16), Hours = Str(r, 17),
                };
            list.Add(card);
            total = r.GetInt64(10);
        }
        return (list, total);
    }

    private static async Task<IReadOnlyList<Store>> StoresAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var list = new List<Store>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Store
            {
                StoreId = r.GetInt64(0), MemberId = r.GetGuid(1), SiteId = r.GetInt32(2), Name = r.GetString(3),
                Tagline = Str(r, 4), Description = Str(r, 5), ShopUrl = Str(r, 6), HasLogo = r.GetBoolean(7),
                Status = r.GetString(8), MonthlyPriceCents = r.GetInt32(9), CreatedAt = r.GetFieldValue<DateTimeOffset>(10),
                UpdatedAt = r.GetFieldValue<DateTimeOffset>(11), ApprovedAt = Time(r, 12), TrialEndsAt = Time(r, 13),
                PaidUntil = Time(r, 14), IsListed = r.GetBoolean(15), ClickCount = r.GetInt64(16),
                CategoryId = Int(r, 17), SubcategoryId = Int(r, 18), CountryCode = Str(r, 19), City = Str(r, 20),
                Address = Str(r, 21), Phone = Str(r, 22), Whatsapp = Str(r, 23), Email = Str(r, 24),
                BookingUrl = Str(r, 25), MenuUrl = Str(r, 26), VideoUrl = Str(r, 27),
                Ways = InOrder(r.GetFieldValue<string[]>(28)), MainWay = r.GetString(29), VisitMode = Str(r, 30),
                Worldwide = r.GetBoolean(31), Serves = r.GetFieldValue<string[]>(32), AppStoreUrl = Str(r, 33),
                GooglePlayUrl = Str(r, 34), DeliveryUrl = Str(r, 35), DeliveryUrl2 = Str(r, 36), RemoteUrl = Str(r, 37),
                InstagramUrl = Str(r, 38), FacebookUrl = Str(r, 39), Hours = Str(r, 40), PinPlaced = r.GetBoolean(41),
            });
        return list;
    }

    private static IReadOnlyList<string> InOrder(string[] ways) => BusinessWay.All.Where(ways.Contains).ToArray();

    private static int? Int(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);

    private static IReadOnlyDictionary<string, string> Names(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTimeOffset? Time(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
}
