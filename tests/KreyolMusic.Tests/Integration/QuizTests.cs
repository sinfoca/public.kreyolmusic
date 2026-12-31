using System.Net;
using System.Text.Json.Nodes;
using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Translation;
using Microsoft.Extensions.DependencyInjection;

namespace KreyolMusic.Tests.Integration;

/// <summary>Stands in for DeepSeek: writes "Question n?" with the right answer second.</summary>
public sealed class FakeQuizWriter : IQuizWriter
{
    public List<QuizDraftJob> Asked { get; } = [];
    public Func<QuizDraftJob, QuizDraftAnswer>? Answers { get; set; }

    public bool IsConfigured => true;
    public string Model => "fake";
    public (string, decimal) Prepare(QuizDraftJob job) => ("{}", 0.01m);

    public Task<QuizDraftAnswer> SendAsync(QuizDraftJob job, string requestJson, CancellationToken ct = default)
    {
        Asked.Add(job);
        return Task.FromResult(Answers?.Invoke(job)
            ?? new QuizDraftAnswer(new QuizText($"Question {Asked.Count}?", ["Wrong A", "Right B", "Wrong C", "Wrong D"], 2, "Because B."), "The proof.", null, 0.001m, 10, 10));
    }
}

/// <summary>The daily quiz: drafting, approval, one question a day, answers with and without an account, and translation.</summary>
public sealed class QuizTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new(); // 21 December 2026, 7 AM in Montréal
    private static readonly DateOnly Day1 = new(2026, 12, 21);

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<int> DraftAsync() => _factory.Services.GetRequiredService<QuizDrafter>().RunAsync(Day1);

    private static async Task LongArticlesAsync() => await Fans.ExecAsync(
        "update fans.translation_setting set enabled = true; update public.tnews_localized set nl_description = '<p>' || repeat('Gwoka is a drum music. ', 40) || '</p>' where is_original_text");

    private static async Task<long> AddAsync(string question, DateOnly? day) => (long)(await Fans.ScalarAsync(
        "insert into fans.quiz_question (status, show_on, question, answers, correct, explanation, source_kind, source_id, created_at, updated_at) values (@s, @d, @q, array['Wrong A', 'Right B', 'Wrong C', 'Wrong D'], 2, 'Because B.', 'news', '1538', now(), now()) returning quiz_id",
        ("s", day is null ? "draft" : "approved"), ("d", (object?)day ?? DBNull.Value), ("q", question)))!;

    private static async Task<string> Html(HttpClient client, string url)
    {
        var r = await client.GetAsync(url);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{url}: {r.StatusCode} {r.Location()}");
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    private async Task<HttpClient> OwnerAsync()
    {
        var owner = _factory.Browser();
        var r = await owner.SubmitFormAsync("/admin/sign-in", new() { ["Email"] = "owner@example.com", ["Password"] = "owner-pass-1" });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return owner;
    }

    private static Task<HttpResponseMessage> Answer(HttpClient c, long id, int choice) =>
        c.SubmitFormAsync("/en/quiz", new() { ["quizId"] = id.ToString(), ["choice"] = choice.ToString() });

    [DbFact]
    public async Task Drafts_come_from_public_texts_once_each_and_stop_when_translation_is_off()
    {
        Assert.Equal(0, await DraftAsync()); // switched off
        await LongArticlesAsync();
        while (await DraftAsync() > 0) { }
        var asked = _factory.QuizWriter.Asked;
        Assert.InRange(asked.Count, 1, 10);
        Assert.Equal(asked.Count, asked.Select(a => (a.Kind, a.ItemId)).Distinct().Count());
        Assert.DoesNotContain(asked, a => a.ItemId == "1600"); // pending
        Assert.Equal((long)asked.Count, await Fans.ScalarAsync("select count(*) from fans.quiz_question where status = 'draft' and show_on is null"));
        Assert.Equal(0.001m * asked.Count, await Fans.ScalarAsync("select sum(actual_usd) from fans.translation_spend where kind = 'quiz_draft'"));
        Assert.Contains("no question today", await Html(_factory.Browser(), "/en/quiz")); // nothing shows without approval
    }

    [DbFact]
    public async Task No_more_than_ten_drafts_wait()
    {
        await LongArticlesAsync();
        for (var i = 0; i < 9; i++) await AddAsync($"Old {i}?", null);
        Assert.Equal(1, await DraftAsync());
        Assert.Equal(9, _factory.QuizWriter.Asked[0].Recent.Count);
        Assert.Equal(0, await DraftAsync());
    }

    [DbFact]
    public async Task A_refused_request_puts_the_text_back_and_an_unusable_draft_does_not()
    {
        await LongArticlesAsync();
        _factory.QuizWriter.Answers = _ => throw new TranslationRefusedException("No credit left.", stopRun: true);
        Assert.Equal(0, await DraftAsync());
        Assert.Single(_factory.QuizWriter.Asked);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.quiz_source"));
        _factory.QuizWriter.Answers = _ => new(null, null, "No proof.", 0.001m, 1, 1);
        await DraftAsync();
        Assert.True((long)(await Fans.ScalarAsync("select count(*) from fans.quiz_source where outcome = 'failed' and note = 'No proof.'"))! > 0);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.quiz_question"));
    }

    [DbFact]
    public async Task An_admin_approves_moves_and_rejects_and_each_day_has_one_question()
    {
        var (a, b, c) = (await AddAsync("Alpha?", null), await AddAsync("Beta?", null), await AddAsync("Gamma?", null));
        var owner = await OwnerAsync();
        Assert.Contains("Alpha?", await Html(owner, "/admin/quiz"));
        Task<HttpResponseMessage> Do(string handler, long id, string date = "") =>
            owner.SubmitFormAsync("/admin/quiz", new() { ["id"] = id.ToString(), ["date"] = date }, "/admin/quiz?handler=" + handler);
        Task<object?> DayOf(long id) => Fans.ScalarAsync("select show_on::text from fans.quiz_question where quiz_id = @i", ("i", id));

        await Do("approve", a);
        await Do("approve", b);
        Assert.Equal("2026-12-21", await DayOf(a));
        Assert.Equal("2026-12-22", await DayOf(b));
        await Do("approve", c, "2026-12-22");
        Assert.Contains("already has a question", await Html(owner, "/admin/quiz"));
        await Do("approve", c, "2026-12-20");
        await Do("approve", a, "2027-01-01"); // its day has come
        Assert.IsType<DBNull>(await DayOf(c));
        Assert.Equal("2026-12-21", await DayOf(a));
        await Do("approve", b, "2027-01-01");
        Assert.Equal("2027-01-01", await DayOf(b));
        await Do("reject", a);
        Assert.IsType<DBNull>(await DayOf(a));
        Assert.Contains("Alpha?", await Html(owner, "/admin/quiz?status=rejected"));
        Assert.Equal(4L, await Fans.ScalarAsync("select count(*) from fans.admin_log where action like 'quiz.%'"));
    }

    [DbFact]
    public async Task Admins_write_and_edit_questions_and_only_with_the_community_section()
    {
        var owner = await OwnerAsync();
        async Task<HttpResponseMessage> Save(string url, string question, string correct)
        {
            var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
            var token = System.Text.RegularExpressions.Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
            return await owner.PostAsync(url, new FormUrlEncodedContent([new("__RequestVerificationToken", token), new("question", question),
                new("answers", "One"), new("answers", "Two"), new("answers", "Three"), new("answers", "Four"), new("correct", correct), new("explanation", "Because it is.")]));
        }
        Assert.Equal(HttpStatusCode.OK, (await Save("/admin/quiz/new", "No right answer?", "0")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Save("/admin/quiz/new", "How many?", "3")).StatusCode);
        var id = await Fans.ScalarAsync("select quiz_id from fans.quiz_question where created_by is not null and answers[correct] = 'Three'");
        await Save($"/admin/quiz/{id}", "How many now?", "4");
        Assert.Equal("Four", await Fans.ScalarAsync("select answers[correct] from fans.quiz_question where question = 'How many now?'"));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/admin/quiz/999")).StatusCode);

        await Fans.ExecAsync("insert into fans.admin_access (user_id, sections) values ('00000000-0000-0000-0000-000000000006', '{news}') on conflict (user_id) do update set sections = '{news}', is_owner = false");
        var editor = _factory.Browser();
        await editor.SubmitFormAsync("/admin/sign-in", new() { ["Email"] = "editor@example.com", ["Password"] = "editor-pass-1" });
        Assert.Equal("/admin", (await editor.GetAsync("/admin/quiz")).Location());
    }

    [DbFact]
    public async Task A_visitor_answers_once_without_an_account_and_the_answer_is_hidden_until_then()
    {
        var id = await AddAsync("Which drum?", Day1);
        await AddAsync("Tomorrow's?", Day1.AddDays(1));
        await AddAsync("Yesterday's?", Day1.AddDays(-1));
        var visitor = _factory.Browser();
        var before = await Html(visitor, "/en/quiz");
        Assert.Contains("Which drum?", before);
        Assert.DoesNotContain("✓", before);
        Assert.DoesNotContain("Right answer", before);
        Assert.DoesNotContain("Tomorrow's?", before);
        Assert.Contains("Yesterday's?", before);
        Assert.Contains("Which drum?", await Html(visitor, "/en"));

        Assert.Equal("/en/quiz#quiz", (await Answer(visitor, id, 1)).Location());
        var after = await Html(visitor, "/en/quiz");
        Assert.Contains("Not this time.", after);
        Assert.Contains("Because B.", after);
        Assert.Contains("href=\"/en/news/1538\"", after);
        await visitor.SubmitFormAsync("/en/sign-in", new() { ["quizId"] = id.ToString(), ["choice"] = "2" }, "/en/quiz");
        Assert.Contains("Not this time.", await Html(visitor, "/en/quiz"));
        Assert.Contains("You answered today", await Html(visitor, "/en"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.quiz_answer"));
    }

    [DbFact]
    public async Task An_answer_given_before_signing_in_becomes_the_members()
    {
        var id = await AddAsync("Which drum?", Day1);
        var client = _factory.Browser();
        await Answer(client, id, 2);
        await client.SubmitFormAsync("/en/sign-in", new() { ["Email"] = "fan@example.com" });
        await client.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("fan@example.com") });
        await client.SubmitFormAsync("/en/join", new() { ["DisplayName"] = "Ti Fan", ["PreferredLang"] = "en", ["SiteId"] = "", ["AcceptTerms"] = "true" });
        var page = await Html(client, "/en/quiz");
        Assert.Contains("1 day in a row", page);
        Assert.Contains("1 right out of 1", page);
        Assert.Equal((short)2, await Fans.ScalarAsync("select choice from fans.quiz_answer"));
        var data = JsonNode.Parse(await client.GetStringAsync("/en/account/data"))!;
        Assert.Equal("Right B", (string?)data["quiz"]![0]!["answer"]);
    }

    [DbFact]
    public async Task Days_in_a_row_skip_days_without_a_question_and_break_on_a_missed_one()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        var ids = new List<long>();
        foreach (var d in new[] { 0, 1, 3, 4, 5 }) ids.Add(await AddAsync($"Day {d}?", Day1.AddDays(d))); // none on day 2
        async Task<string> On(int day, int? index, int choice = 2)
        {
            _factory.Time.SetUtcNow(new DateTimeOffset(2026, 12, 21 + day, 12, 0, 0, TimeSpan.Zero));
            if (index is { } i) await Answer(fan, ids[i], choice);
            return await Html(fan, "/en/quiz");
        }
        Assert.Contains("1 day in a row", await On(0, 0));
        Assert.Contains("2 days in a row", await On(1, 1, 1));
        Assert.Contains("3 days in a row", await On(3, 2));
        await On(4, 0); // an old question can't be answered any more
        Assert.Equal(3L, await Fans.ScalarAsync("select count(*) from fans.quiz_answer"));
        var last = await On(5, 4);
        Assert.Contains("1 day in a row", last); // day 4 was missed
        Assert.Contains("3 right out of 4", last);
    }

    [DbFact]
    public async Task The_day_changes_at_midnight_in_Montreal()
    {
        await AddAsync("First?", Day1);
        await AddAsync("Second?", Day1.AddDays(1));
        _factory.Time.SetUtcNow(new DateTimeOffset(2026, 12, 22, 4, 59, 0, TimeSpan.Zero));
        Assert.Contains("<h2 id=\"quiz-question\" lang=\"en\">First?", await Html(_factory.Browser(), "/en/quiz"));
        _factory.Time.SetUtcNow(new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero));
        Assert.Contains("<h2 id=\"quiz-question\" lang=\"en\">Second?", await Html(_factory.Browser(), "/en/quiz"));
    }

    [DbFact]
    public async Task Approved_questions_are_translated_first_and_corrections_stay_until_the_english_changes()
    {
        await AddAsync("A draft?", null);
        var id = await AddAsync("Which drum?", Day1);
        await Fans.ExecAsync("update fans.translation_setting set enabled = true");
        Assert.Contains("Which drum?", await Html(_factory.Browser(), "/ht/quiz")); // English until then
        var runner = _factory.Services.GetRequiredService<TranslationRunner>();
        await runner.RunAsync();
        Assert.Equal(6, _factory.Translator.Sent.Take(7).Count(j => j.Kind == "quiz" && j.Lang != "en") );
        Assert.DoesNotContain(_factory.Translator.Sent, j => j.Fields.Values.Contains("A draft?"));
        Assert.Contains("[ht] Which drum?", await Html(_factory.Browser(), "/ht/quiz"));

        var owner = await OwnerAsync();
        var html = await (await owner.GetAsync($"/admin/quiz/{id}")).Content.ReadAsStringAsync();
        var token = System.Text.RegularExpressions.Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        await owner.PostAsync($"/admin/quiz/{id}?handler=translation", new FormUrlEncodedContent([new("__RequestVerificationToken", token), new("language", "ht"),
            new("question", "Ki tanbou?"), new("answers", "A"), new("answers", "B"), new("answers", "C"), new("answers", "D"), new("explanation", "Paske se B.")]));
        await runner.RunAsync();
        Assert.Contains("Ki tanbou?", await Html(_factory.Browser(), "/ht/quiz"));
        await Fans.ExecAsync("update fans.quiz_question set question = 'What drum?' where quiz_id = @i", ("i", id));
        Assert.Contains("What drum?", await Html(_factory.Browser(), "/ht/quiz"));
        await runner.RunAsync();
        Assert.Contains("[ht] What drum?", await Html(_factory.Browser(), "/ht/quiz"));
    }

    [DbFact]
    public async Task The_scripts_run_twice_and_roll_back()
    {
        var dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "database"))) dir = Path.GetDirectoryName(dir)!;
        Task<string> Sql(string name) => File.ReadAllTextAsync(Path.Combine(dir, "database", "fans", name));
        await AddAsync("Kept?", Day1);
        await Fans.ExecAsync("update fans.translation_setting set kinds = '{news}'");
        await Fans.ExecAsync(await Sql("036_quiz.sql"));
        Assert.Equal(new[] { "news" }, await Fans.ScalarAsync("select kinds from fans.translation_setting"));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.quiz_question"));
        await Fans.ExecAsync(await Sql("036_quiz.down.sql"));
        await Fans.ExecAsync(await Sql("027_translation.sql"));
        await Fans.ScalarAsync("select count(*) from fans.fn_public_admin_translation_progress_list()");
    }
}
