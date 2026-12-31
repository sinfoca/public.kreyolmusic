using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/quiz/new and /admin/quiz/{id}: a question's English text and, once approved, its translations.</summary>
public sealed class QuizEditModel(CurrentAdmin current, IQuizStore quiz, QuizDay day, IAdminStore admins, TimeProvider time) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Community;

    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    public QuizText Text { get; private set; } = new("", ["", "", "", ""], 0, "");
    public AdminQuiz? Saved { get; private set; }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Translations { get; private set; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();
    public string? Error { get; private set; }

    public static IEnumerable<string> OtherLanguages => Languages.All.Where(l => l != Languages.Default);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return NotFound();
        if (Saved is not null) Text = Saved.Text;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? question, string?[] answers, int correct, string? explanation, CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return NotFound();
        Text = new QuizText(One(question), Enumerable.Range(0, QuizText.AnswerCount).Select(i => One(answers.ElementAtOrDefault(i))).ToList(), correct, One(explanation));
        if ((Error = Text.Problem()) is not null) return Page();
        var now = time.GetUtcNow();
        var (id, outcome) = await quiz.SaveAsync(Admin.UserId, Id, Text, now, ct);
        if (outcome == "not_found") return NotFound();
        if (outcome != "ok") { Error = "Not saved."; return Page(); }
        await admins.LogAsync(Admin.UserId, Admin.Email, Id is null ? "quiz.create" : "quiz.edit", $"{id}: {Text.Question}", HttpContext.ClientIp(), now, ct);
        SetFlash(Saved?.Status == QuizStatus.Approved ? "Saved. If the text changed, it is translated again within a few minutes." : "Saved.");
        return Redirect($"/admin/quiz?status={Saved?.Status ?? QuizStatus.Draft}#quiz-{id}");
    }

    public async Task<IActionResult> OnPostTranslationAsync(string? language, string? question, string?[] answers, string? explanation, CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Saved is null || !OtherLanguages.Contains(language)) return NotFound();
        var t = new QuizText(One(question), Enumerable.Range(0, QuizText.AnswerCount).Select(i => One(answers.ElementAtOrDefault(i))).ToList(), Saved.Text.Correct, One(explanation));
        var problem = t.Problem();
        if (problem is null)
        {
            var fields = new Dictionary<string, string> { ["question"] = t.Question, ["explanation"] = t.Explanation };
            for (var i = 0; i < t.Answers.Count; i++) fields[$"answer{i + 1}"] = t.Answers[i];
            var now = time.GetUtcNow();
            if (await quiz.SaveTranslationAsync(Admin.UserId, Saved.QuizId, language!, fields, now, ct) == "ok")
                await admins.LogAsync(Admin.UserId, Admin.Email, "quiz.translation", $"{Saved.QuizId}: {language}", HttpContext.ClientIp(), now, ct);
            else problem = "only approved questions have translations.";
        }
        SetFlash(problem is null ? $"The {Languages.NativeName(language!)} text is saved." : $"The {Languages.NativeName(language!)} text was not saved. {problem}");
        return Redirect($"/admin/quiz/{Saved.QuizId}#lang-{language}");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Title = Id is null ? "Write a question" : "Edit the question";
        if (Id is not { } id) return true;
        Saved = await quiz.AdminGetAsync(Admin.UserId, id, day.Today, ct);
        if (Saved?.Status == QuizStatus.Approved) Translations = await quiz.TranslationsAsync(Admin.UserId, id, ct);
        return Saved is not null;
    }

    private static string One(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
