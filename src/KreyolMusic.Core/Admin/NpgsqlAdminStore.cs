using System.Net;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

/// <summary>IAdminStore over the fans.fn_public_admin_* functions (database/fans/012_admin.sql).</summary>
public sealed class NpgsqlAdminStore(NpgsqlDataSource db) : IAdminStore
{
    public async Task<AdminUser?> GetAsync(Guid userId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_item", P("p_user_id", userId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<IReadOnlyList<AdminUser>> ListAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AdminUser>();
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    public async Task<AdminOutcome> SaveAccessAsync(Guid actorId, Guid userId, IReadOnlyList<string> sections, bool isOwner,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_access_save", P("p_actor_id", actorId), P("p_user_id", userId),
            P("p_sections", NpgsqlDbType.Array | NpgsqlDbType.Text, sections.ToArray()), P("p_is_owner", isOwner), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    public async Task LogAsync(Guid? userId, string? email, string action, string? detail, IPAddress? ip, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_log_insert", P("p_user_id", NpgsqlDbType.Uuid, userId),
            P("p_email", NpgsqlDbType.Text, email), P("p_action", action), P("p_detail", NpgsqlDbType.Text, detail),
            P("p_ip", NpgsqlDbType.Inet, ip), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AdminLogEntry>> RecentLogAsync(int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_log_list", P("p_limit", limit));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AdminLogEntry>();
        while (await r.ReadAsync(ct))
            list.Add(new AdminLogEntry(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetFieldValue<DateTimeOffset>(5)));
        return list;
    }

    public async Task<int> CountFailuresAsync(string email, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_failures_count", P("p_email", email), P("p_since", since));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task RecordFailureAsync(string email, IPAddress? ip, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_failure_insert", P("p_email", email),
            P("p_ip", NpgsqlDbType.Inet, ip), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ClearFailuresAsync(string email, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_failures_clear", P("p_email", email));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<AdminOutcome> SetSocialStatusAsync(Guid actorId, string kind, long id, string status, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_social_status_set", P("p_actor_id", actorId), P("p_kind", kind),
            P("p_item_id", id), P("p_status", status), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    public async Task<AdminOutcome> SetBusinessStatusAsync(Guid actorId, long storeId, string status, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_business_status_set", P("p_actor_id", actorId),
            P("p_store_id", storeId), P("p_status", status), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    public async Task<AdminArticlePage> ArticlesAsync(AdminArticleQuery q, CancellationToken ct = default)
    {
        var page = Math.Max(1, q.Page);
        await using var cmd = Call(db, "fans.fn_public_admin_article_list",
            P("p_state", NpgsqlDbType.Text, q.State), P("p_site_id", NpgsqlDbType.Integer, q.SiteId),
            P("p_subcategory_id", NpgsqlDbType.Integer, q.SubcategoryId), P("p_lang", NpgsqlDbType.Text, q.Lang),
            P("p_pattern", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(q.Search) ? null : Like(q.Search)),
            P("p_from", NpgsqlDbType.TimestampTz, q.From is { } f ? new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null),
            P("p_to", NpgsqlDbType.TimestampTz, q.To is { } t ? new DateTimeOffset(t.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null),
            P("p_author", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(q.Author) ? null : Like(q.Author)),
            P("p_limit", q.PageSize), P("p_offset", (page - 1) * q.PageSize));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var items = new List<AdminArticle>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            items.Add(new AdminArticle(r.GetInt64(0), r.IsDBNull(1) ? 0 : r.GetInt32(1), r.GetString(2), Str(r, 3), Str(r, 4), r.GetFieldValue<string[]>(5),
                r.IsDBNull(6) ? null : r.GetInt32(6), Str(r, 7), Str(r, 8), Str(r, 9), r.GetString(10),
                r.IsDBNull(11) ? null : r.GetFieldValue<DateTimeOffset>(11), r.IsDBNull(12) ? null : r.GetFieldValue<DateTimeOffset>(12)));
            total = r.GetInt64(13);
        }
        return new AdminArticlePage(items, total, page, q.PageSize);
    }

    public async Task<IReadOnlyDictionary<string, long>> ArticleCountsAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_article_counts");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var counts = new Dictionary<string, long>();
        while (await r.ReadAsync(ct)) counts[r.GetString(0)] = r.GetInt64(1);
        return counts;
    }

    public async Task<FanStats> FanStatsAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_dash_fans", P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new FanStats(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5));
    }

    public async Task<IReadOnlyList<DailyStat>> DailyStatsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_dash_daily", P("p_from", from), P("p_to", to));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<DailyStat>();
        while (await r.ReadAsync(ct))
            list.Add(new DailyStat(r.GetFieldValue<DateOnly>(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)));
        return list;
    }

    public async Task<IReadOnlyList<TopArticle>> TopArticlesAsync(DateOnly since, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_dash_top_articles", P("p_since", since), P("p_limit", limit));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TopArticle>();
        while (await r.ReadAsync(ct)) list.Add(new TopArticle(r.GetInt64(0), r.GetString(1), Str(r, 2), r.GetInt64(3)));
        return list;
    }

    public async Task<ArticleGaps> ArticleGapsAsync(IReadOnlyList<string> langs, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_dash_gaps",
            P("p_langs", NpgsqlDbType.Array | NpgsqlDbType.Text, langs.ToArray()), P("p_limit", limit));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArticleGap>();
        long noImage = 0, untranslated = 0;
        while (await r.ReadAsync(ct))
        {
            list.Add(new ArticleGap(r.GetInt64(0), r.GetString(1), Str(r, 2), r.GetBoolean(3), r.GetFieldValue<string[]>(4)));
            noImage = r.GetInt64(5);
            untranslated = r.GetInt64(6);
        }
        return new ArticleGaps(list, noImage, untranslated);
    }

    public async Task<IReadOnlyList<UpcomingEvent>> UpcomingEventsAsync(DateOnly today, int days, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_dash_upcoming", P("p_today", today), P("p_days", days));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<UpcomingEvent>();
        while (await r.ReadAsync(ct))
            list.Add(new UpcomingEvent(r.GetInt64(0), r.GetString(1), r.GetString(2), Str(r, 3), r.GetFieldValue<DateOnly>(4),
                r.IsDBNull(5) ? null : r.GetInt32(5)));
        return list;
    }

    public async Task<IReadOnlyList<TrialEnding>> TrialsEndingAsync(DateTimeOffset now, int days, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_dash_trials", P("p_now", now), P("p_days", days));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TrialEnding>();
        while (await r.ReadAsync(ct))
            list.Add(new TrialEnding(r.GetInt64(0), r.GetString(1), Str(r, 2), r.GetString(3), r.GetFieldValue<DateTimeOffset>(4)));
        return list;
    }

    public async Task<AdminArticleDraft?> ArticleAsync(long newsId, string? lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_article_item", P("p_news_id", newsId), P("p_lang", NpgsqlDbType.Text, lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new AdminArticleDraft(r.GetInt64(0), r.IsDBNull(1) ? 0 : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2),
            StateOf(Str(r, 3), Str(r, 4)), Str(r, 5), r.IsDBNull(6) ? null : r.GetFieldValue<DateOnly>(6), r.GetBoolean(7), Str(r, 8),
            r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9), r.IsDBNull(10) ? null : r.GetFieldValue<DateTimeOffset>(10),
            Str(r, 11), Str(r, 12), Str(r, 13), Str(r, 14), Str(r, 15), r.GetFieldValue<string[]>(16));
    }

    public async Task<(long? NewsId, AdminOutcome Outcome)> SaveArticleAsync(Guid actorId, long? newsId, ArticleForm form,
        string body, bool setMedia, string? mediaPath, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_article_save", P("p_actor_id", actorId),
            P("p_news_id", NpgsqlDbType.Bigint, newsId), P("p_site_id", form.SiteId),
            P("p_subcategory_id", NpgsqlDbType.Integer, form.SubcategoryId), P("p_lang", form.Lang),
            P("p_title", NpgsqlDbType.Text, form.Title), P("p_summary", NpgsqlDbType.Text, form.Summary), P("p_body", body),
            P("p_set_media", setMedia), P("p_media_path", NpgsqlDbType.Text, mediaPath),
            P("p_hero_date", NpgsqlDbType.Date, form.HeroDate), P("p_breaking", form.IsBreaking), P("p_action", form.Action),
            P("p_refresh_translations", form.RefreshTranslations), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, AdminOutcome.Invalid);
        return (r.IsDBNull(0) ? null : r.GetInt64(0), Outcome(r.GetString(1)));
    }

    /// <summary>Same rule as fans.fn_public_admin_article_state.</summary>
    private static string StateOf(string? news, string? review) => review switch
    {
        "deleted" => ArticleStates.Removed,
        "published" when news == "published" => ArticleStates.Live,
        "pending" => ArticleStates.Pending,
        _ => ArticleStates.Offline,
    };

    /// <summary>An ILIKE pattern that matches the text anywhere, with % and _ taken literally.</summary>
    private static string Like(string text) =>
        "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static AdminUser Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetFieldValue<string[]>(3), r.GetBoolean(4));

    private static AdminOutcome Outcome(string? s) => s switch
    {
        "ok" => AdminOutcome.Ok,
        "not_allowed" => AdminOutcome.NotAllowed,
        "not_found" => AdminOutcome.NotFound,
        "last_owner" => AdminOutcome.LastOwner,
        _ => AdminOutcome.Invalid,
    };
}
