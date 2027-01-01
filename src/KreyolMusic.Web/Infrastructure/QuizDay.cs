using System.Globalization;
using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Today's question and what this visitor did with it. Choice: what they picked (1 to 4), or null.
/// Stats: only for a signed-in member.</summary>
public sealed record QuizToday(QuizQuestion Question, int? Choice, QuizStats? Stats)
{
    public bool IsRight => Choice == Question.Text.Correct;
}

/// <summary>The daily quiz for the current visitor. Members' answers are kept in the database. Everyone else's stays in a
/// cookie on their device for two days, and becomes theirs if they sign in the same day.</summary>
public sealed class QuizDay(IQuizStore quiz, TimeProvider time)
{
    private const string Cookie = "km_quiz";

    /// <summary>The day changes at midnight in Montréal, as on the home page.</summary>
    public DateOnly Today => DateOnly.FromDateTime(ContestText.Local(time.GetUtcNow()));

    public async Task<QuizToday?> GetAsync(HttpContext ctx, string lang, CancellationToken ct = default)
    {
        var today = Today;
        if ((await quiz.ListAsync(today, today, lang, ct)).FirstOrDefault() is not { } q) return null;
        var kept = Kept(ctx, q.QuizId);
        if (ctx.User.MemberId() is not { } me) return new(q, kept, null);
        var stats = await quiz.StatsAsync(me, today, ct);
        if (stats.Choice is null && kept is { } choice && await quiz.AnswerAsync(me, q.QuizId, choice, today, time.GetUtcNow(), ct) == "ok")
        {
            stats = await quiz.StatsAsync(me, today, ct);
            ctx.Response.Cookies.Delete(Cookie);
        }
        return new(q, stats.Choice ?? kept, stats);
    }

    /// <summary>Records the first answer; later ones change nothing.</summary>
    public async Task AnswerAsync(HttpContext ctx, long quizId, int choice, CancellationToken ct = default)
    {
        if (choice is < 1 or > QuizText.AnswerCount || Kept(ctx, quizId) is not null) return;
        // Someone who joined but hasn't picked a name yet can't answer as a member: theirs waits in the cookie.
        if (ctx.User.MemberId() is { } me && await quiz.AnswerAsync(me, quizId, choice, Today, time.GetUtcNow(), ct) != "not_allowed") return;
        ctx.Response.Cookies.Append(Cookie, string.Create(CultureInfo.InvariantCulture, $"{quizId}.{choice}"), new CookieOptions
        {
            HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromDays(2), IsEssential = true,
        });
    }

    private static int? Kept(HttpContext ctx, long quizId) =>
        ctx.Request.Cookies[Cookie]?.Split('.') is [var id, var choice] && long.TryParse(id, CultureInfo.InvariantCulture, out var q) && q == quizId
        && int.TryParse(choice, CultureInfo.InvariantCulture, out var c) && c is >= 1 and <= QuizText.AnswerCount ? c : null;

    /// <summary>Where to read more. Null when the source is no longer public. The page itself adds the slug.</summary>
    public static string? SourceUrl(QuizSource? s, string lang) => s switch
    {
        { Title: null } or null => null,
        { Kind: "event" } => $"{SiteUrls.Events(lang)}/{s.Id}",
        { Kind: "artist" } => $"{SiteUrls.Artists(lang)}/{s.Id}",
        _ => $"{SiteUrls.NewsList(lang)}/{s.Id}",
    };
}
