using System.Text.Encodings.Web;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Quiz;

/// <summary>A question's own words, without its day. Correct counts from 1.</summary>
public sealed record QuizText(string Question, IReadOnlyList<string> Answers, int Correct, string Explanation)
{
    public const int AnswerCount = 4;
    public const int MaxQuestion = 200, MaxAnswer = 80, MaxExplanation = 500;

    public string RightAnswer => Answers[Correct - 1];

    /// <summary>What is wrong with it, in English for the admin, or null.</summary>
    public string? Problem()
    {
        if (Question.Length is < 5 or > MaxQuestion) return $"The question must have 5 to {MaxQuestion} characters.";
        if (Answers.Count != AnswerCount || Answers.Any(a => a.Length is 0 or > MaxAnswer))
            return $"Fill in {AnswerCount} answers of at most {MaxAnswer} characters.";
        if (Answers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != AnswerCount) return "Two answers are the same.";
        if (Correct is < 1 or > AnswerCount) return "Choose the right answer.";
        return Explanation.Length is < 5 or > MaxExplanation ? $"The explanation must have 5 to {MaxExplanation} characters." : null;
    }
}

/// <summary>The article, historical event or artist a question comes from. Title is null when the public can't read it any more.</summary>
public sealed record QuizSource(string Kind, string Id, string? Title);

/// <summary>A day's question as a visitor reads it. Lang: the language of its text. Shares: how many members picked each answer.</summary>
public sealed record QuizQuestion(long QuizId, DateOnly Day, string Lang, QuizText Text, QuizSource? Source, IReadOnlyList<int> Shares)
{
    /// <summary>Per cent of members who were right, once enough of them answered to say so.</summary>
    public int? PercentRight => Shares.Sum() is var n and >= 5 ? (int)Math.Round(100.0 * Shares[Text.Correct - 1] / n) : null;
}

/// <summary>Choice: what the member picked today. Streak: questions answered in a row.</summary>
public sealed record QuizStats(int? Choice, int Streak, int Answered, int Correct);

public static class QuizStatus
{
    public const string Draft = "draft", Approved = "approved", Rejected = "rejected";
    public static readonly IReadOnlyList<string> All = [Draft, Approved, Rejected];
}

/// <summary>A question as admins see it. Langs: the languages it is translated into.</summary>
public sealed record AdminQuiz(long QuizId, string Status, DateOnly? Day, QuizText Text, QuizSource? Source, string? Quote, bool ByAi,
    IReadOnlyList<string> Langs, int Answered, int AnsweredRight);

/// <summary>DaysReady: days filled from today on. NextFree: the first day without a question.</summary>
public sealed record QuizCounts(int Drafts, int DaysReady, DateOnly NextFree);

/// <summary>A text to write a question from. Body may be HTML. Recent: questions not to ask again.</summary>
public sealed record QuizDraftJob(string Kind, string ItemId, string Title, string Body, IReadOnlyList<string> Recent);

public interface IQuizStore
{
    /// <summary>The questions of these days, newest first; in English where they aren't translated yet.</summary>
    Task<IReadOnlyList<QuizQuestion>> ListAsync(DateOnly from, DateOnly to, string lang, CancellationToken ct = default);
    Task<QuizStats> StatsAsync(Guid memberId, DateOnly today, CancellationToken ct = default);
    /// <summary>ok, already, closed, not_allowed or invalid.</summary>
    Task<string> AnswerAsync(Guid memberId, long quizId, int choice, DateOnly today, DateTimeOffset now, CancellationToken ct = default);
    Task<string> ExportAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>The next text to write a question from, or null: enough are waiting, or drafting is off.</summary>
    Task<QuizDraftJob?> ClaimDraftAsync(DateOnly today, DateTimeOffset now, CancellationToken ct = default);
    Task SaveDraftAsync(QuizDraftJob job, QuizText text, string quote, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>skipped or failed; null puts the text back, to be tried again.</summary>
    Task CloseDraftAsync(QuizDraftJob job, string? outcome, string? note, CancellationToken ct = default);

    Task<IReadOnlyList<AdminQuiz>> AdminListAsync(Guid actorId, string status, DateOnly today, CancellationToken ct = default);
    Task<AdminQuiz?> AdminGetAsync(Guid actorId, long quizId, DateOnly today, CancellationToken ct = default);
    Task<QuizCounts> CountsAsync(DateOnly today, CancellationToken ct = default);
    /// <summary>quizId null: a new one. ok, not_allowed or not_found.</summary>
    Task<(long? Id, string Outcome)> SaveAsync(Guid actorId, long? quizId, QuizText text, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>day null: the first free one. ok, not_allowed, not_found, past or taken.</summary>
    Task<(DateOnly? Day, string Outcome)> ApproveAsync(Guid actorId, long quizId, DateOnly? day, DateOnly today, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>Back to draft, or rejected.</summary>
    Task<string> SetStatusAsync(Guid actorId, long quizId, string status, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>By language: question, answer1 to answer4 and explanation.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> TranslationsAsync(Guid actorId, long quizId, CancellationToken ct = default);
    Task<string> SaveTranslationAsync(Guid actorId, long quizId, string lang, IReadOnlyDictionary<string, string> fields, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>IQuizStore over the functions in database/fans/036_quiz.sql.</summary>
public sealed class NpgsqlQuizStore(NpgsqlDataSource db) : IQuizStore
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public Task<IReadOnlyList<QuizQuestion>> ListAsync(DateOnly from, DateOnly to, string lang, CancellationToken ct = default) =>
        ReadAsync(Call(db, "fans.fn_public_quiz_list", P("p_from", from), P("p_to", to), P("p_lang", lang)), r => new QuizQuestion(
            r.GetInt64(0), r.GetFieldValue<DateOnly>(1), r.GetString(2),
            new QuizText(r.GetString(3), r.GetFieldValue<string[]>(4), r.GetInt16(5), r.GetString(6)),
            Source(r, 7), r.GetFieldValue<int[]>(10)), ct);

    public async Task<QuizStats> StatsAsync(Guid memberId, DateOnly today, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_quiz_stats", P("p_member_id", memberId), P("p_today", today)),
            r => new QuizStats(r.IsDBNull(0) ? null : r.GetInt16(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)), ct))[0];

    public Task<string> AnswerAsync(Guid memberId, long quizId, int choice, DateOnly today, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_quiz_answer", P("p_member_id", memberId), P("p_quiz_id", quizId), P("p_choice", choice),
            P("p_today", today), P("p_now", now)), ct);

    public Task<string> ExportAsync(Guid memberId, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_quiz_export", P("p_member_id", memberId)), ct);

    public async Task<QuizDraftJob?> ClaimDraftAsync(DateOnly today, DateTimeOffset now, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_quiz_draft_claim", P("p_today", today), P("p_now", now)), r => new QuizDraftJob(
            r.GetString(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2), r.GetString(3), r.GetFieldValue<string[]>(4)), ct)).FirstOrDefault();

    public async Task SaveDraftAsync(QuizDraftJob job, QuizText t, string quote, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_quiz_draft_save", [P("p_kind", job.Kind), P("p_item_id", job.ItemId), .. Text(t),
            P("p_quote", quote), P("p_now", now)]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task CloseDraftAsync(QuizDraftJob job, string? outcome, string? note, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_quiz_draft_close", P("p_kind", job.Kind), P("p_item_id", job.ItemId),
            P("p_outcome", NpgsqlDbType.Text, outcome), P("p_note", NpgsqlDbType.Text, note));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<IReadOnlyList<AdminQuiz>> AdminListAsync(Guid actorId, string status, DateOnly today, CancellationToken ct = default) =>
        AdminReadAsync(actorId, status, null, today, ct);

    public async Task<AdminQuiz?> AdminGetAsync(Guid actorId, long quizId, DateOnly today, CancellationToken ct = default) =>
        (await AdminReadAsync(actorId, null, quizId, today, ct)).FirstOrDefault();

    public async Task<QuizCounts> CountsAsync(DateOnly today, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_admin_quiz_counts", P("p_today", today)),
            r => new QuizCounts(r.GetInt32(0), r.GetInt32(1), r.GetFieldValue<DateOnly>(2)), ct))[0];

    public async Task<(long? Id, string Outcome)> SaveAsync(Guid actorId, long? quizId, QuizText text, DateTimeOffset now, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_admin_quiz_save", [P("p_actor_id", actorId), P("p_quiz_id", NpgsqlDbType.Bigint, quizId), .. Text(text), P("p_now", now)]),
            r => (r.IsDBNull(0) ? (long?)null : r.GetInt64(0), r.GetString(1)), ct))[0];

    public async Task<(DateOnly? Day, string Outcome)> ApproveAsync(Guid actorId, long quizId, DateOnly? day, DateOnly today, DateTimeOffset now, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_admin_quiz_approve", P("p_actor_id", actorId), P("p_quiz_id", quizId),
                P("p_show_on", NpgsqlDbType.Date, day), P("p_today", today), P("p_now", now)),
            r => (r.IsDBNull(0) ? (DateOnly?)null : r.GetFieldValue<DateOnly>(0), r.GetString(1)), ct))[0];

    public Task<string> SetStatusAsync(Guid actorId, long quizId, string status, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_admin_quiz_set_status", P("p_actor_id", actorId), P("p_quiz_id", quizId), P("p_status", status), P("p_now", now)), ct);

    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> TranslationsAsync(Guid actorId, long quizId, CancellationToken ct = default) =>
        (await ReadAsync(Call(db, "fans.fn_public_admin_quiz_translation_list", P("p_actor_id", actorId), P("p_quiz_id", quizId)),
            r => (Lang: r.GetString(0), Fields: JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(1))!), ct))
        .ToDictionary(x => x.Lang, x => (IReadOnlyDictionary<string, string>)x.Fields);

    public Task<string> SaveTranslationAsync(Guid actorId, long quizId, string lang, IReadOnlyDictionary<string, string> fields, DateTimeOffset now, CancellationToken ct = default) =>
        TextAsync(Call(db, "fans.fn_public_admin_quiz_translation_save", P("p_actor_id", actorId), P("p_quiz_id", quizId), P("p_lang", lang),
            P("p_fields", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(fields, Json)), P("p_now", now)), ct);

    private static NpgsqlParameter[] Text(QuizText t) => [P("p_question", t.Question), P("p_answers", t.Answers.ToArray()),
        P("p_correct", t.Correct), P("p_explanation", t.Explanation)];

    private static QuizSource? Source(NpgsqlDataReader r, int at) =>
        r.IsDBNull(at) ? null : new QuizSource(r.GetString(at), r.GetString(at + 1), r.IsDBNull(at + 2) ? null : r.GetString(at + 2));

    private Task<IReadOnlyList<AdminQuiz>> AdminReadAsync(Guid actorId, string? status, long? quizId, DateOnly today, CancellationToken ct) =>
        ReadAsync(Call(db, "fans.fn_public_admin_quiz_list", P("p_actor_id", actorId), P("p_status", NpgsqlDbType.Text, status),
            P("p_quiz_id", NpgsqlDbType.Bigint, quizId), P("p_today", today)), r => new AdminQuiz(
            r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetFieldValue<DateOnly>(2),
            new QuizText(r.GetString(3), r.GetFieldValue<string[]>(4), r.GetInt16(5), r.GetString(6)), Source(r, 7),
            r.IsDBNull(10) ? null : r.GetString(10), r.GetBoolean(11), r.GetFieldValue<string[]>(12), r.GetInt32(13), r.GetInt32(14)), ct);

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(NpgsqlCommand command, Func<NpgsqlDataReader, T> read, CancellationToken ct)
    {
        await using var cmd = command;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<T>();
        while (await r.ReadAsync(ct)) list.Add(read(r));
        return list;
    }

    private static async Task<string> TextAsync(NpgsqlCommand command, CancellationToken ct)
    {
        await using var cmd = command;
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
