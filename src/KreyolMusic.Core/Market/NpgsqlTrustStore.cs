using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Market;

/// <summary>ITrustStore over the fans.fn_public_trust_* functions (database/fans/038_business_trust.sql).</summary>
public sealed class NpgsqlTrustStore(NpgsqlDataSource db) : ITrustStore
{
    private const NpgsqlDbType TextArray = NpgsqlDbType.Array | NpgsqlDbType.Text;

    public async Task<IReadOnlyDictionary<long, TrustCard>> CardsAsync(IReadOnlyCollection<long> storeIds, DateTimeOffset now, CancellationToken ct = default)
    {
        if (storeIds.Count == 0) return new Dictionary<long, TrustCard>();
        await using var cmd = Call(db, "fans.fn_public_trust_card_list", P("p_store_ids", storeIds.ToArray()), P("p_now", now));
        return (await ListAsync(cmd, r => new TrustCard(r.GetInt64(0), r.GetBoolean(1), r.GetInt32(2), Val<decimal>(r, "average"), r.GetBoolean(4)), ct))
            .ToDictionary(c => c.StoreId);
    }

    public async Task<TrustDetail> DetailAsync(long storeId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_detail", P("p_store_id", storeId), P("p_now", now));
        return (await ListAsync(cmd, r => new TrustDetail(Get<bool>(r, "verified"), InOrder(Get<string[]>(r, "checks")), Val<DateTimeOffset>(r, "verified_at"),
            Val<DateTimeOffset>(r, "expires_at"), Val<DateTimeOffset>(r, "paused_at"), Get<int>(r, "review_count"), Val<decimal>(r, "average"),
            Get<int[]>(r, "star_counts"), Get<bool>(r, "has_notice"), Str(r, "notice"), Val<DateTimeOffset>(r, "notice_at")), ct))
            .FirstOrDefault() ?? TrustDetail.None;
    }

    public async Task<IReadOnlyList<StoreReview>> ReviewsAsync(long storeId, int limit, int offset, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_review_list", P("p_store_id", storeId), P("p_limit", limit), P("p_offset", offset));
        return await ListAsync(cmd, Review, ct);
    }

    public async Task<MyReview?> MyReviewAsync(long storeId, Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_review_mine", P("p_store_id", storeId), P("p_member_id", memberId));
        return (await ListAsync(cmd, r => new MyReview(Get<long>(r, "review_id"), Get<short>(r, "stars"), Get<string>(r, "bought"),
            Get<DateOnly>(r, "bought_on"), Get<string>(r, "body"), Get<string>(r, "status"), Str(r, "decision_reason"), Str(r, "dispute_state")), ct))
            .FirstOrDefault();
    }

    public async Task<string> SaveReviewAsync(long storeId, Guid memberId, ReviewInput v, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_review_save", P("p_store_id", storeId), P("p_member_id", memberId),
            P("p_stars", v.Stars), P("p_bought", v.Bought), P("p_bought_on", v.BoughtOn), P("p_body", v.Body),
            P("p_receipt", NpgsqlDbType.Bytea, v.Receipt?.Content), P("p_receipt_type", NpgsqlDbType.Text, v.Receipt?.FileType), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<bool> DeleteReviewAsync(long storeId, Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_review_delete", P("p_store_id", storeId), P("p_member_id", memberId));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> ReportAsync(long storeId, Guid memberId, long? reviewId, string reason, string details,
        IReadOnlyList<PrivateFile> files, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_report_add", P("p_store_id", storeId), P("p_member_id", memberId),
            P("p_review_id", NpgsqlDbType.Bigint, reviewId), P("p_reason", reason), P("p_details", details), P("p_now", now));
        if (await cmd.ExecuteScalarAsync(ct) is not long id) return false;
        foreach (var f in files)
        {
            await using var add = Call(db, "fans.fn_public_trust_report_file_add", P("p_report_id", id), P("p_member_id", memberId),
                P("p_content", f.Content), P("p_file_type", f.FileType), P("p_now", now));
            await add.ExecuteNonQueryAsync(ct);
        }
        return true;
    }

    public async Task<IReadOnlyDictionary<long, OwnerTrust>> MineAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_mine_list", P("p_member_id", memberId), P("p_now", now));
        return (await ListAsync(cmd, r => new OwnerTrust(Get<long>(r, "store_id"), Get<bool>(r, "verified"), Val<DateTimeOffset>(r, "expires_at"),
            Val<DateTimeOffset>(r, "paused_at"), Get<string[]>(r, "paused_fields"), Str(r, "request_status"), Str(r, "request_message"),
            Str(r, "request_phone"), Str(r, "request_best_time"), Str(r, "request_place"), Str(r, "request_business"),
            Get<string[]>(r, "request_files"), Get<int>(r, "review_count"), Val<decimal>(r, "average"), Get<int>(r, "unanswered"),
            Get<bool>(r, "has_notice")), ct)).ToDictionary(o => o.StoreId);
    }

    public async Task<string> AskBadgeAsync(long storeId, Guid memberId, BadgeInput q, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_badge_ask", P("p_store_id", storeId), P("p_member_id", memberId),
            P("p_phone", q.Phone), P("p_best_time", NpgsqlDbType.Text, q.BestTime), P("p_place_kind", q.PlaceKind),
            P("p_business_kind", q.BusinessKind), P("p_place", NpgsqlDbType.Bytea, q.Place?.Content),
            P("p_place_type", NpgsqlDbType.Text, q.Place?.FileType), P("p_business", NpgsqlDbType.Bytea, q.Business?.Content),
            P("p_business_type", NpgsqlDbType.Text, q.Business?.FileType), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<StoreReview>> OwnerReviewsAsync(long storeId, Guid memberId, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_owner_review_list", P("p_store_id", storeId), P("p_member_id", memberId), P("p_limit", limit));
        return await ListAsync(cmd, r => Review(r) with { DisputeState = Str(r, "dispute_state") }, ct);
    }

    public async Task<bool> ReplyAsync(long reviewId, Guid memberId, string? reply, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_review_reply", P("p_review_id", reviewId), P("p_member_id", memberId),
            P("p_reply", NpgsqlDbType.Text, reply), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> DisputeAsync(long reviewId, Guid memberId, string reason, string? text, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_review_dispute", P("p_review_id", reviewId), P("p_member_id", memberId),
            P("p_reason", reason), P("p_text", NpgsqlDbType.Text, text), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<TrustCounts> CountsAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_counts", P("p_actor_id", actorId), P("p_now", now));
        return (await ListAsync(cmd, r => new TrustCounts(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4)), ct))
            .FirstOrDefault() ?? TrustCounts.None;
    }

    public async Task<IReadOnlyList<BadgeRequest>> RequestsAsync(Guid actorId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_request_list", P("p_actor_id", actorId));
        return await ListAsync(cmd, r => new BadgeRequest(Get<long>(r, "request_id"), Get<long>(r, "store_id"), Get<string>(r, "name"),
            Get<string>(r, "status"), Get<string>(r, "phone"), Str(r, "best_time"), Get<string>(r, "place_kind"), Get<string>(r, "business_kind"),
            Get<string[]>(r, "done"), Str(r, "admin_note"), Str(r, "message"), Get<DateTimeOffset>(r, "created_at"),
            Get<DateTimeOffset>(r, "updated_at"), Str(r, "store_phone"), Str(r, "address"), Str(r, "city"), Str(r, "country_code"),
            Val<int>(r, "category_id"), Val<int>(r, "subcategory_id"), Person(r, "owner"), Val<Guid>(r, "place_file"), Val<Guid>(r, "business_file")), ct);
    }

    public async Task<string> DecideRequestAsync(Guid actorId, long requestId, DateTimeOffset seen, string action, IReadOnlyList<string> done,
        string? note, string? message, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_request_decide", P("p_actor_id", actorId), P("p_request_id", requestId),
            P("p_updated_at", seen), P("p_action", action), P("p_done", TextArray, done.ToArray()), P("p_note", NpgsqlDbType.Text, note),
            P("p_message", NpgsqlDbType.Text, message), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<BadgeHolder>> BadgesAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_badge_list", P("p_actor_id", actorId), P("p_now", now));
        return await ListAsync(cmd, r => new BadgeHolder(Get<long>(r, "store_id"), Get<string>(r, "name"), Str(r, "phone"), Str(r, "whatsapp"),
            Str(r, "address"), Str(r, "city"), Str(r, "country_code"), Get<DateTimeOffset>(r, "verified_at"), Get<DateTimeOffset>(r, "expires_at"),
            Val<DateTimeOffset>(r, "paused_at"), Get<string[]>(r, "paused_fields"), Person(r, "owner")), ct);
    }

    public async Task<string> SetBadgeAsync(Guid actorId, long storeId, bool keep, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_badge_set", P("p_actor_id", actorId), P("p_store_id", storeId),
            P("p_keep", keep), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<TrustCase>> CasesAsync(Guid actorId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_case_list", P("p_actor_id", actorId), P("p_now", now));
        return await ListAsync(cmd, r => new TrustCase(Get<long>(r, "store_id"), Get<string>(r, "name"), Get<string>(r, "status"),
            Get<DateTimeOffset>(r, "created_at"), Val<int>(r, "category_id"), Str(r, "city"), Str(r, "country_code"), Get<bool>(r, "verified"),
            Str(r, "notice"), Val<DateTimeOffset>(r, "notice_at"), Get<int>(r, "open_reports"), Person(r, "owner")), ct);
    }

    public async Task<IReadOnlyList<StoreReport>> ReportsAsync(Guid actorId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_report_list", P("p_actor_id", actorId));
        return await ListAsync(cmd, r => new StoreReport(Get<long>(r, "report_id"), Get<long>(r, "store_id"), Get<string>(r, "reason"),
            Get<string>(r, "details"), Get<DateTimeOffset>(r, "created_at"), Str(r, "reporter"), Get<string>(r, "reporter_email"),
            Get<Guid[]>(r, "files"), Val<long>(r, "review_id"), Str(r, "review_body"), Val<short>(r, "review_stars"), Str(r, "reviewer")), ct);
    }

    public async Task<IReadOnlyList<TrustEvent>> EventsAsync(Guid actorId, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_event_list", P("p_actor_id", actorId), P("p_limit", limit));
        return await ListAsync(cmd, r => new TrustEvent(Get<long>(r, "store_id"), Get<string>(r, "name"), Get<string>(r, "action"),
            Str(r, "note"), Get<DateTimeOffset>(r, "created_at")), ct);
    }

    public async Task<string> ActOnCaseAsync(Guid actorId, long storeId, string action, string? text, long lastReport, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_case_act", P("p_actor_id", actorId), P("p_store_id", storeId),
            P("p_action", action), P("p_text", NpgsqlDbType.Text, text), P("p_last_report", lastReport), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<AdminReview>> AdminReviewsAsync(Guid actorId, string tab, long? reviewId, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_review_list", P("p_actor_id", actorId), P("p_tab", tab),
            P("p_review_id", NpgsqlDbType.Bigint, reviewId), P("p_limit", limit));
        return await ListAsync(cmd, r => new AdminReview(Get<long>(r, "review_id"), Get<long>(r, "store_id"), Get<string>(r, "store_name"),
            Get<string>(r, "status"), Get<short>(r, "stars"), Get<string>(r, "bought"), Get<DateOnly>(r, "bought_on"), Get<string>(r, "body"),
            Get<DateTimeOffset>(r, "created_at"), Get<DateTimeOffset>(r, "updated_at"), Get<bool>(r, "receipt_checked"), Val<Guid>(r, "receipt_file"),
            Str(r, "reply"), Str(r, "dispute"), Str(r, "dispute_text"), Str(r, "dispute_state"), Val<DateTimeOffset>(r, "disputed_at"),
            Person(r, "reviewer", "reviewer"), Get<DateTimeOffset>(r, "reviewer_since"), Get<int>(r, "reviewer_reviews"), Person(r, "owner")), ct);
    }

    public async Task<string> DecideReviewAsync(Guid actorId, long reviewId, DateTimeOffset seen, string action, bool receiptOk, string? reason,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_review_decide", P("p_actor_id", actorId), P("p_review_id", reviewId),
            P("p_updated_at", seen), P("p_action", action), P("p_receipt_ok", receiptOk), P("p_reason", NpgsqlDbType.Text, reason), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<PrivateFile?> FileAsync(Guid actorId, Guid fileId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_trust_admin_file", P("p_actor_id", actorId), P("p_file_id", fileId));
        return (await ListAsync(cmd, r => new PrivateFile((byte[])r[0], r.GetString(1)), ct)).FirstOrDefault();
    }

    private static StoreReview Review(NpgsqlDataReader r) => new(Get<long>(r, "review_id"), Str(r, "reviewer"), Get<short>(r, "stars"),
        Get<string>(r, "bought"), Get<DateOnly>(r, "bought_on"), Get<string>(r, "body"), Get<bool>(r, "receipt_checked"),
        Get<DateTimeOffset>(r, "created_at"), Str(r, "reply"), Val<DateTimeOffset>(r, "replied_at"));

    private static Contact Person(NpgsqlDataReader r, string who, string? nameColumn = null) =>
        new(Str(r, nameColumn ?? who + "_name"), Get<string>(r, who + "_email"), Get<string>(r, who + "_lang"));

    private static IReadOnlyList<string> InOrder(string[] checks) => TrustCheck.All.Where(checks.Contains).ToArray();

    private static async Task<IReadOnlyList<T>> ListAsync<T>(NpgsqlCommand cmd, Func<NpgsqlDataReader, T> read, CancellationToken ct)
    {
        var list = new List<T>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(read(r));
        return list;
    }

    private static T Get<T>(NpgsqlDataReader r, string column) => r.GetFieldValue<T>(r.GetOrdinal(column));
    private static T? Val<T>(NpgsqlDataReader r, string column) where T : struct => r.IsDBNull(r.GetOrdinal(column)) ? null : Get<T>(r, column);
    private static string? Str(NpgsqlDataReader r, string column) => r.IsDBNull(r.GetOrdinal(column)) ? null : Get<string>(r, column);
}
