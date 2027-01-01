using System.Globalization;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/quiz: drafts to approve or reject, the days that are filled, and what was rejected.</summary>
public sealed class QuizModel(CurrentAdmin current, IQuizStore quiz, IQuizWriter writer, ITranslationStore translations, QuizDay day,
    IAdminStore admins, TimeProvider time) : AdminPageModel(current)
{
    /// <summary>Fewer days ready than this is worth a warning.</summary>
    public const int LowDays = 7;

    protected override string? RequiredSection => AdminSections.Community;

    public string Status { get; private set; } = QuizStatus.Draft;
    public IReadOnlyList<AdminQuiz> Items { get; private set; } = [];
    public QuizCounts Counts { get; private set; } = null!;
    public DateOnly Today { get; private set; }

    /// <summary>Why no new drafts arrive, or null.</summary>
    public string? Stopped { get; private set; }

    public static string Date(DateOnly d) => d.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture);

    public async Task OnGetAsync(string? status, CancellationToken ct)
    {
        Title = "Quiz";
        Today = day.Today;
        if (status is not null && QuizStatus.All.Contains(status)) Status = status;
        Items = await quiz.AdminListAsync(Admin.UserId, Status, Today, ct);
        Counts = await quiz.CountsAsync(Today, ct);
        var settings = await translations.GetSettingsAsync(time.GetUtcNow(), ct);
        Stopped = !writer.IsConfigured ? "No DeepSeek key was found in Azure, so no questions are drafted."
            : !settings.Enabled ? "Automatic translation is off, and drafting stops with it. An owner can switch it on under Settings, Translations."
            : settings.MonthlyCapUsd - settings.MonthUsd < 0.01m ? "This month's limit for AI is reached. Drafting starts again next month, or when an owner raises the limit under Settings, Translations."
            : null;
    }

    public async Task<IActionResult> OnPostApproveAsync(long id, string? date, CancellationToken ct)
    {
        DateOnly? on = null;
        if (!string.IsNullOrWhiteSpace(date))
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return Back(QuizStatus.Draft, "Not saved: that date is not valid.");
            on = d;
        }
        var before = await quiz.AdminGetAsync(Admin.UserId, id, day.Today, ct);
        var (given, outcome) = await quiz.ApproveAsync(Admin.UserId, id, on, day.Today, time.GetUtcNow(), ct);
        if (outcome == "not_found" || before is null) return NotFound();
        if (outcome == "ok") await LogAsync("quiz.approve", id, $"{given:yyyy-MM-dd}: {before.Text.Question}", ct);
        return Back(before.Status, outcome switch
        {
            "ok" => $"It will show on {Date(given!.Value)}.",
            "taken" => $"Not saved: {Date(given!.Value)} already has a question.",
            "past" => "Not saved: choose a day that hasn't passed. A question whose day has come can't be moved.",
            _ => "Not saved.",
        });
    }

    public Task<IActionResult> OnPostRejectAsync(long id, CancellationToken ct) => SetAsync(id, QuizStatus.Rejected, "quiz.reject", "Rejected.", ct);

    public Task<IActionResult> OnPostDraftAsync(long id, CancellationToken ct) => SetAsync(id, QuizStatus.Draft, "quiz.draft", "It is back among the questions to approve.", ct);

    private async Task<IActionResult> SetAsync(long id, string status, string action, string done, CancellationToken ct)
    {
        if (await quiz.AdminGetAsync(Admin.UserId, id, day.Today, ct) is not { } before) return NotFound();
        var ok = await quiz.SetStatusAsync(Admin.UserId, id, status, time.GetUtcNow(), ct) == "ok";
        if (ok) await LogAsync(action, id, before.Text.Question, ct);
        return Back(before.Status, ok ? done : "Not saved.");
    }

    private Task LogAsync(string action, long id, string detail, CancellationToken ct) =>
        admins.LogAsync(Admin.UserId, Admin.Email, action, $"{id}: {detail}", HttpContext.ClientIp(), time.GetUtcNow(), ct);

    private RedirectResult Back(string status, string message)
    {
        SetFlash(message);
        return Redirect("/admin/quiz?status=" + status);
    }
}
