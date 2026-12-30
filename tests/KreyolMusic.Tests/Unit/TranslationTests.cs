using System.Net;
using System.Text;
using System.Text.Json;
using KreyolMusic.Core.Translation;

namespace KreyolMusic.Tests.Unit;

public sealed class TranslationTests
{
    private static readonly TranslationJob Job = new("news", "7", "fr", "en",
        new Dictionary<string, string> { ["title"] = "Hello", ["body"] = "<p>See <a href=\"https://x.org/?a=1&amp;b=2\">this</a></p>" }, "h");

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (DeepSeekTranslator Translator, Handler Handler) Make(HttpStatusCode status, string body)
    {
        var handler = new Handler(status, body);
        return (new(new HttpClient(handler) { BaseAddress = new("https://api.deepseek.com/") }, new DeepSeekOptions { ApiKey = " k " }), handler);
    }

    private static string Answer(object content, string finish = "stop") => JsonSerializer.Serialize(new
    {
        choices = new[] { new { finish_reason = finish, message = new { content = JsonSerializer.Serialize(content) } } },
        usage = new { prompt_tokens = 1000, prompt_cache_hit_tokens = 400, completion_tokens = 500 },
    });

    [Fact]
    public async Task Sends_the_text_and_counts_the_cost_from_the_usage()
    {
        var (t, handler) = Make(HttpStatusCode.OK, Answer(new { fields = new { title = "Bonjour", body = "<p>Voir <a href=\"https://x.org/?a=1&b=2\">ceci</a></p>" } }));
        var request = t.Prepare(Job);
        var answer = await t.SendAsync(request);
        Assert.Null(answer.Problem);
        Assert.Equal("Bonjour", answer.Fields!["title"]);
        // 400 cached at 0.006, 600 at 0.30 and 500 out at 1.20 dollars per million.
        Assert.Equal(0.000783m, answer.Usd); // rounded up from 0.0007824
        Assert.True(request.MaxUsd > answer.Usd);
        Assert.Equal("https://api.deepseek.com/chat/completions", handler.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer k", handler.Request.Headers.Authorization!.ToString());
        using var sent = JsonDocument.Parse(request.RequestJson);
        Assert.Equal("deepseek-flash", sent.RootElement.GetProperty("model").GetString());
        Assert.Equal("disabled", sent.RootElement.GetProperty("thinking").GetProperty("type").GetString());
        Assert.Contains("French", sent.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
    }

    [Fact]
    public void A_text_checked_in_its_own_language_is_sent_with_its_language_unknown()
    {
        var (t, _) = Make(HttpStatusCode.OK, "{}");
        string Sent(TranslationJob job)
        {
            using var sent = JsonDocument.Parse(t.Prepare(job).RequestJson);
            using var text = JsonDocument.Parse(sent.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            return text.RootElement.GetProperty("believed_source_language").GetString()!;
        }
        Assert.Equal("English", Sent(Job));
        Assert.Equal("unknown", Sent(Job with { Kind = "thread", SourceLang = "fr" }));
    }

    [Fact]
    public async Task A_cut_off_answer_is_paid_for_but_not_used()
    {
        var (t, _) = Make(HttpStatusCode.OK, Answer(new { fields = new { title = "Bonjour" } }, "length"));
        var answer = await t.SendAsync(t.Prepare(Job));
        Assert.Null(answer.Fields);
        Assert.NotNull(answer.Problem);
        Assert.True(answer.Usd > 0);
    }

    [Theory]
    [InlineData(401, true)]
    [InlineData(402, true)]
    [InlineData(429, true)]
    [InlineData(503, true)]
    [InlineData(400, false)]
    public async Task Refusals_say_whether_to_stop_the_run(int status, bool stop)
    {
        var (t, _) = Make((HttpStatusCode)status, "{}");
        var e = await Assert.ThrowsAsync<TranslationRefusedException>(() => t.SendAsync(t.Prepare(Job)));
        Assert.Equal(stop, e.StopRun);
    }

    [Theory]
    [InlineData("""{"fields":{"title":"Bonjour","body":"<p>Voir ceci</p>"}}""")] // lost the link
    [InlineData("""{"fields":{"title":"Bonjour","body":"<p>Voir <a href=\"https://evil.org\">ceci</a></p>"}}""")]
    [InlineData("""{"fields":{"title":"Bonjour","body":"<p>Voir <a href=\"https://x.org/?a=1&amp;b=2\">ceci</a></p><script>x()</script>"}}""")]
    [InlineData("""{"fields":{"title":"","body":"<p>Voir <a href=\"https://x.org/?a=1&amp;b=2\">ceci</a></p>"}}""")]
    [InlineData("""{"fields":{"title":"Bonjour"}}""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void Answers_that_change_the_page_are_refused(string answer)
    {
        var (fields, problem) = TranslationCheck.Read(Job.Fields, answer);
        Assert.Null(fields);
        Assert.NotNull(problem);
    }

    [Theory]
    [InlineData("Passionnate about the kreyol culture. Want to get more people to understand what unite us.",
        "Passionate about the kreyol culture. Want to get more people to understand what unites us.", true)]
    [InlineData("Aly est un éducateur et un passionné de culture.les valeurs humanistes son leitmotiv !",
        "Aly est un éducateur et un passionné de culture. Les valeurs humanistes sont son leitmotiv !", true)]
    [InlineData("クレオール文化が大好きです。", "クレオール文化が大好きです！", true)]
    [InlineData("How many languages do y'all speak?", "Combien de langues parlez-vous ?", false)]
    [InlineData("¿Cuántos idiomas habla la gente de la comunidad criolla?", "Quantas línguas as pessoas da comunidade crioula falam?", false)]
    [InlineData("Amazing beat https://example.com/en/music/releases/16/larose-missile-727", "Un rythme incroyable https://example.com/en/music/releases/16/larose-missile-727", false)]
    public void A_corrected_copy_in_the_writers_own_language_is_not_a_translation(string original, string answer, bool same)
    {
        var source = new Dictionary<string, string> { ["body"] = original };
        var json = JsonSerializer.Serialize(new { fields = new { body = answer } });
        Assert.Equal(same, TranslationCheck.Read(source, json, ownLanguage: true).Fields is null);
        Assert.Null(TranslationCheck.Read(source, json, ownLanguage: true).Problem);
        Assert.NotNull(TranslationCheck.Read(source, json).Fields);
    }

    [Fact]
    public void Text_already_in_the_language_has_no_translation_and_no_problem() =>
        Assert.Equal((null, null), TranslationCheck.Read(Job.Fields, """{"same_language": true}"""));
}
