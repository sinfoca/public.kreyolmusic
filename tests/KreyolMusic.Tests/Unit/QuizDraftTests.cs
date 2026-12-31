using System.Text.Json;
using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Translation;

namespace KreyolMusic.Tests.Unit;

public sealed class QuizDraftTests
{
    private static readonly QuizDraftJob Job = new("news", "7", "Gwoka", "<p>Le gwoka est né en <b>Guadeloupe</b>&nbsp;; il se joue avec le tambour «&nbsp;ka&nbsp;».</p><script>x()</script>", []);

    private static string Draft(string question = "Which island is gwoka from?", string correct = "Guadeloupe", string[]? wrong = null,
        string quote = "Le gwoka est né en Guadeloupe ; il se joue avec le tambour \"ka\"", string explanation = "Gwoka was born in Guadeloupe.") => JsonSerializer.Serialize(new
    { question, correct, wrong = wrong ?? ["Haiti", "Dominica", "Curaçao"], explanation, quote });

    [Fact]
    public void The_right_answer_is_found_again_after_mixing()
    {
        var places = new HashSet<int>();
        for (var seed = 0; seed < 40; seed++)
        {
            var (text, quote, problem) = QuizCheck.Read(Job, Draft(), new Random(seed));
            Assert.Null(problem);
            Assert.Equal("Guadeloupe", text!.RightAnswer);
            Assert.StartsWith("Le gwoka", quote);
            places.Add(text.Correct);
        }
        Assert.Equal(4, places.Count);
    }

    [Fact]
    public void Unusable_drafts_are_refused()
    {
        string?[] drafts =
        [
            null, "[]", "{}", Draft(quote: "Gwoka comes from the island of Guadeloupe"), Draft(quote: ""),
            Draft(question: "Which music was born in Guadeloupe?"), Draft(wrong: ["Haiti", "guadeloupe", "Curaçao"]), Draft(wrong: ["Haiti"]),
            Draft(question: "Which <b>island</b> is it?"), Draft(quote: "x()x()x()x()x()x()"),
        ];
        Assert.All(drafts, d => Assert.NotNull(QuizCheck.Read(Job, d, new Random(1)).Problem));
    }

    [Theory]
    [InlineData("The text says gwoka was born in Guadeloupe.", false)]
    [InlineData("The synopsis says that it was born there.", false)]
    [InlineData("The recipe instructs to bake it.", false)]
    [InlineData("According to the article, it was born there.", false)]
    [InlineData("The author Maryse Condé wrote about it. The recipe serves six.", true)]
    [InlineData("Its songs carry the text of old work chants.", true)]
    public void Explanations_tell_the_fact_and_not_what_the_article_says(string explanation, bool isFine) =>
        Assert.Equal(isFine, QuizCheck.Read(Job, Draft(explanation: explanation), new Random(1)).Problem is null);

    [Fact]
    public void Nothing_to_ask_is_not_a_problem()
    {
        var (text, _, problem) = QuizCheck.Read(Job, """{"skip": true}""", new Random(1));
        Assert.Null(text);
        Assert.Null(problem);
    }

    [Fact]
    public void The_service_reads_plain_text_and_the_cost_is_small()
    {
        var (json, max) = new DeepSeekQuizWriter(new HttpClient(), new DeepSeekOptions { ApiKey = "k" }).Prepare(Job);
        using var sent = JsonDocument.Parse(json);
        var user = sent.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
        Assert.Contains("Le gwoka est né en Guadeloupe", user.Replace("  ", " "));
        Assert.DoesNotContain("x()", user);
        Assert.InRange(max, 0.0001m, 0.01m);
    }
}
