using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Quiz;

/// <summary>/{lang}/quiz: today's question, then the answer with why and where to read more, and last week's questions.
/// Anyone can answer; members also keep a row of days and a score.</summary>
[EnableRateLimiting("fan-write")]
public sealed class IndexModel(QuizDay day, IQuizStore quiz) : SitePageModel
{
    public const int PastDays = 7;

    public QuizToday? Now { get; private set; }
    public IReadOnlyList<QuizQuestion> Past { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public string ShareUrl => HttpContext.Origin() + SiteUrls.Quiz(Lang);

    public async Task OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        Today = day.Today;
        Now = await day.GetAsync(HttpContext, Lang, ct);
        Past = await quiz.ListAsync(Today.AddDays(-PastDays), Today.AddDays(-1), Lang, ct);
        var meta = new PageMeta
        {
            Title = T("quiz.title") + " | Kreyol Music", Description = T("quiz.lead"), CanonicalPath = SiteUrls.Quiz(Lang), ShareUrl = ShareUrl,
        };
        AddLanguageAlternates(meta, SiteUrls.Quiz);
        Meta = meta;
    }

    public async Task<IActionResult> OnPostAsync(long quizId, int choice, CancellationToken ct)
    {
        await day.AnswerAsync(HttpContext, quizId, choice, ct);
        return Redirect(SiteUrls.Quiz(Lang) + "#quiz");
    }
}
