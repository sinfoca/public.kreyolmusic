using System.Text.Encodings.Web;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Translation;

public interface ITranslationStore
{
    /// <summary>The next text without a translation, or null: switched off, or nothing left.</summary>
    Task<TranslationJob?> ClaimAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Sets aside the most a request can cost. Null when that could pass the month's limit: don't send it.</summary>
    Task<long?> ReserveAsync(PreparedTranslation request, string model, DateTimeOffset now, CancellationToken ct = default);
    Task SettleAsync(long spendId, decimal usd, int inputTokens, int outputTokens, CancellationToken ct = default);
    Task ReleaseAsync(TranslationJob job, CancellationToken ct = default);
    Task FailAsync(TranslationJob job, string error, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>False when the original changed meanwhile and nothing was saved.</summary>
    Task<bool> SaveAsync(TranslationJob job, IReadOnlyDictionary<string, string>? fields, DateTimeOffset now, CancellationToken ct = default);
    Task NoteRunAsync(string? error, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The text of this article, event or artist in <paramref name="lang"/> is an automatic translation nobody has edited.</summary>
    Task<bool> IsAutomaticAsync(string kind, long itemId, string lang, CancellationToken ct = default);

    /// <summary>Translations of threads or contributor bios, by item id. Items without one are left out.</summary>
    Task<IReadOnlyDictionary<string, TranslatedText>> GetTextsAsync(string kind, IReadOnlyCollection<string> itemIds, string lang,
        CancellationToken ct = default);

    /// <summary>Translated poll answers of these threads, by option id. Answers without one are left out.</summary>
    Task<IReadOnlyDictionary<long, string>> GetPollAnswersAsync(IReadOnlyCollection<long> threadIds, string lang, CancellationToken ct = default);

    Task<TranslationSettings> GetSettingsAsync(DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<TranslationProgress>> GetProgressAsync(CancellationToken ct = default);
    Task<string?> SaveSettingsAsync(Guid actorId, bool enabled, decimal monthlyCapUsd, IReadOnlyList<string> kinds, DateTimeOffset now,
        CancellationToken ct = default);
    Task<string?> RetryFailedAsync(Guid actorId, CancellationToken ct = default);
}

/// <summary>ITranslationStore over the functions in database/fans/027_translation.sql and 042_poll_translation.sql.</summary>
public sealed class NpgsqlTranslationStore(NpgsqlDataSource db) : ITranslationStore
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<TranslationJob?> ClaimAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_claim", P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new TranslationJob(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
            JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(4))!, r.GetString(5));
    }

    public async Task<long?> ReserveAsync(PreparedTranslation request, string model, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_spend_reserve", [.. Key(request.Job),
            P("p_model", model), P("p_max_usd", request.MaxUsd), P("p_now", now)]);
        return await cmd.ExecuteScalarAsync(ct) as long?;
    }

    public async Task SettleAsync(long spendId, decimal usd, int inputTokens, int outputTokens, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_spend_settle", P("p_spend_id", spendId), P("p_usd", usd),
            P("p_input_tokens", inputTokens), P("p_output_tokens", outputTokens));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ReleaseAsync(TranslationJob job, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_release", Key(job));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task FailAsync(TranslationJob job, string error, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_fail", [.. Key(job), P("p_error", error), P("p_now", now)]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> SaveAsync(TranslationJob job, IReadOnlyDictionary<string, string>? fields, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_save", [.. Key(job), P("p_source_hash", job.SourceHash),
            P("p_fields", NpgsqlDbType.Jsonb, fields is null ? null : JsonSerializer.Serialize(fields, Json)), P("p_now", now)]);
        return await cmd.ExecuteScalarAsync(ct) as string == "ok";
    }

    public async Task NoteRunAsync(string? error, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_run_note", P("p_error", NpgsqlDbType.Text, error), P("p_now", now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> IsAutomaticAsync(string kind, long itemId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_translation_is_auto", P("p_kind", kind), P("p_item_id", itemId.ToString()),
            P("p_lang", lang));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyDictionary<string, TranslatedText>> GetTextsAsync(string kind, IReadOnlyCollection<string> itemIds,
        string lang, CancellationToken ct = default)
    {
        var found = new Dictionary<string, TranslatedText>();
        if (itemIds.Count == 0) return found;
        await using var cmd = Call(db, "fans.fn_public_translation_text_list", P("p_kind", kind),
            P("p_item_ids", NpgsqlDbType.Array | NpgsqlDbType.Text, itemIds.ToArray()), P("p_lang", lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            found[r.GetString(0)] = new TranslatedText(r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2));
        return found;
    }

    public async Task<IReadOnlyDictionary<long, string>> GetPollAnswersAsync(IReadOnlyCollection<long> threadIds, string lang,
        CancellationToken ct = default)
    {
        var found = new Dictionary<long, string>();
        if (threadIds.Count == 0) return found;
        await using var cmd = Call(db, "fans.fn_public_translation_answer_list", P("p_thread_ids", threadIds.ToArray()), P("p_lang", lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) found[r.GetInt64(0)] = r.GetString(1);
        return found;
    }

    public async Task<TranslationSettings> GetSettingsAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_translation_item", P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new TranslationSettings(r.GetBoolean(0), r.GetDecimal(1), r.GetFieldValue<string[]>(2),
            r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetDecimal(5), r.GetInt32(6));
    }

    public async Task<IReadOnlyList<TranslationProgress>> GetProgressAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_translation_progress_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TranslationProgress>();
        while (await r.ReadAsync(ct))
            list.Add(new TranslationProgress(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.IsDBNull(4) ? null : r.GetString(4)));
        return list;
    }

    public async Task<string?> SaveSettingsAsync(Guid actorId, bool enabled, decimal monthlyCapUsd, IReadOnlyList<string> kinds,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_translation_save", P("p_actor_id", actorId), P("p_enabled", enabled),
            P("p_monthly_cap_usd", monthlyCapUsd), P("p_kinds", NpgsqlDbType.Array | NpgsqlDbType.Text, kinds.ToArray()), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    public async Task<string?> RetryFailedAsync(Guid actorId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_translation_retry", P("p_actor_id", actorId));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    private static NpgsqlParameter[] Key(TranslationJob job) =>
        [P("p_kind", job.Kind), P("p_item_id", job.ItemId), P("p_lang", job.Lang)];
}
