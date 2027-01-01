using System.Net;
using KreyolMusic.Core.Translation;
using Microsoft.Extensions.DependencyInjection;

namespace KreyolMusic.Tests.Integration;

/// <summary>Stands in for DeepSeek: "translates" by putting the language in front of the text.</summary>
public sealed class FakeTranslator : ITranslator
{
    public List<TranslationJob> Sent { get; } = [];
    public decimal MaxUsd { get; set; } = 0.01m;
    public decimal Usd { get; set; } = 0.001m;
    public Func<TranslationJob, Exception?> Fails { get; set; } = _ => null;
    public Func<TranslationJob, bool> Same { get; set; } = _ => false;
    public Func<TranslationJob, Task> Before { get; set; } = _ => Task.CompletedTask;

    public bool IsConfigured => true;
    public string Model => "fake";
    public PreparedTranslation Prepare(TranslationJob job) => new(job, "{}", MaxUsd);

    public async Task<TranslationAnswer> SendAsync(PreparedTranslation request, CancellationToken ct = default)
    {
        var job = request.Job;
        lock (Sent) Sent.Add(job);
        await Before(job);
        if (Fails(job) is { } e) throw e;
        return new(Same(job) ? null : job.Fields.ToDictionary(f => f.Key, f => $"[{job.Lang}] {f.Value}"), null, Usd, 10, 10);
    }
}

/// <summary>The automatic translation: what it picks, where it saves, the monthly limit, and what visitors and owners see.</summary>
public sealed class TranslationJobTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private FakeTranslator Ai => _factory.Translator;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<int> RunAsync() => _factory.Services.GetRequiredService<TranslationRunner>().RunAsync();

    private async Task RunAllAsync()
    {
        for (var i = 0; i < 20 && await RunAsync() > 0; i++) { }
    }

    private static Task SetAsync(decimal cap, params string[] kinds) => Fans.ExecAsync(
        "update fans.translation_setting set enabled = true, monthly_cap_usd = @c, kinds = @k", ("c", cap), ("k", kinds));

    private static async Task<long> CountAsync(string from) => (long)(await Fans.ScalarAsync("select count(*) from " + from))!;

    private async Task<string> Html(string url)
    {
        var r = await _factory.Browser().GetAsync(url);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{url}: {r.StatusCode} {r.Location()}");
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Nothing_is_sent_until_an_owner_switches_it_on()
    {
        Assert.Equal(0, await RunAsync());
        Assert.Empty(Ai.Sent);
    }

    [DbFact]
    public async Task Fills_the_missing_languages_of_published_articles_and_keeps_existing_ones()
    {
        await SetAsync(10, "news");
        Assert.Equal(TranslationRunner.MaxPerRun, await RunAsync());
        Assert.Equal("1538", Ai.Sent[0].ItemId); // the newest article first
        await RunAllAsync();

        Assert.Equal(0, await CountAsync("generate_series(1, 1) where exists (select from public.tnews n cross join unnest(array['en','ht','fr','es','pt','zh','ja']) l where n.news_status = 'published' and not exists (select from public.tnews_localized x where x.news_id = n.news_id and x.nl_lang = l))"));
        Assert.Equal("Makaya : Le pouvoir sacré des feuilles", await Fans.ScalarAsync("select nl_title from public.tnews_localized where news_id = 1538 and nl_lang = 'fr'"));
        Assert.DoesNotContain(Ai.Sent, j => j.ItemId == "1600"); // pending
        Assert.All(Ai.Sent, j => Assert.Equal("news", j.Kind));

        var sent = Ai.Sent.Count;
        Assert.Equal(0, await RunAsync());
        Assert.Equal(sent, Ai.Sent.Count);
    }

    [DbFact]
    public async Task An_article_says_it_was_translated_until_someone_edits_it()
    {
        await SetAsync(10, "news");
        await RunAllAsync();
        var page = await Html("/es/news/1538/es-makaya-the-sacred-power-of-leaves");
        Assert.Contains("[es] Makaya", page);
        Assert.Contains("Traducido automáticamente.", page);
        Assert.Contains("href=\"/en/news/1538/makaya-the-sacred-power-of-leaves\" hreflang=\"en\"", page);
        Assert.DoesNotContain("Traduit automatiquement", await Html("/fr/news/1538/makaya-le-pouvoir-sacre-des-feuilles"));

        await Fans.ExecAsync("update public.tnews_localized set nl_description = '<p>Revisado</p>' where news_id = 1538 and nl_lang = 'es'");
        Assert.DoesNotContain("Traducido automáticamente.", await Html("/es/news/1538/es-makaya-the-sacred-power-of-leaves"));
    }

    [DbFact]
    public async Task Translations_dropped_by_the_editor_are_made_again()
    {
        await SetAsync(10, "news");
        await RunAllAsync();
        await Fans.ExecAsync("update public.tnews_localized set nl_title = 'New title' where news_id = 1700 and nl_lang = 'fr'");
        await Fans.ExecAsync("delete from public.tnews_localized where news_id = 1700 and nl_lang <> 'fr'");
        await RunAllAsync();
        Assert.Equal("[en] New title", await Fans.ScalarAsync("select nl_title from public.tnews_localized where news_id = 1700 and nl_lang = 'en'"));
    }

    [DbFact]
    public async Task Events_and_artist_biographies_are_saved_in_their_own_tables()
    {
        await SetAsync(10, "event", "artist");
        await RunAllAsync();
        Assert.Equal("[es] LISTEN", await Fans.ScalarAsync("select el_action_text from public.tevent_localized where event_id = 70 and el_lang = 'es'"));
        Assert.Equal(0, await CountAsync("public.tevent_localized where event_id in (3, 6) and el_lang = 'es'"));
        Assert.Equal(1, await CountAsync("public.tartist_localized where artist_id = 5 and al_lang = 'ht'"));
        Assert.Contains("Tradiksyon otomatik.", await Html("/ht/artists/5/dug-g"));
        Assert.Contains("Traducido automáticamente.", await Html("/es/events/70/es-kilti-lakay-show"));
    }

    [DbFact]
    public async Task Threads_and_bios_show_translated_with_the_original_and_edited_ones_are_redone()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        await fan.SubmitFormAsync("/en/community", new() { ["Title"] = "Best konpa song", ["Body"] = "Tell me yours", ["TopicKey"] = "music", ["SiteId"] = "" });
        await SetAsync(10, "thread", "contributor");
        await RunAllAsync();
        Assert.DoesNotContain(Ai.Sent, j => j.Kind == "thread"); // still waiting for approval

        await Fans.ExecAsync("update fans.thread set status = 'active'");
        Ai.Same = j => j.Kind == "thread" && j.Lang == "en";
        await RunAllAsync();
        var id = await Fans.ScalarAsync("select thread_id from fans.thread");
        var page = await Html($"/fr/community/{id}/best-konpa-song");
        Assert.Contains("<h1>[fr] Best konpa song</h1>", page);
        Assert.Contains("Traduit automatiquement. Lire l'original", page);
        Assert.Contains("<strong>Best konpa song</strong>", page);
        Assert.Contains("[fr] Best konpa song", await Html("/fr/community"));
        await Fans.ExecAsync("insert into fans.weekly_question (thread_id) select thread_id from fans.thread");
        Assert.Contains("[fr] Best konpa song", await Html("/fr"));
        await Fans.ExecAsync("delete from fans.weekly_question");
        Assert.DoesNotContain("Translated automatically", await Html($"/en/community/{id}/best-konpa-song"));
        Assert.Contains("[fr] Journalist covering kompa.", await Html("/fr/contributors/00000000-0000-0000-0000-000000000002/joel-bertrand"));
        Assert.DoesNotContain(Ai.Sent, j => j.Fields.Values.Any(v => v.Contains("Ti Fan") || v.Contains("fan@example.com")));

        // An edited thread shows as written until it is translated again; a deleted one leaves nothing behind.
        await Fans.ExecAsync("update fans.thread set body = 'Edited'");
        Assert.DoesNotContain("[fr]", await Html($"/fr/community/{id}/best-konpa-song"));
        await RunAllAsync();
        Assert.Contains("[fr] Edited", await Html($"/fr/community/{id}/best-konpa-song"));
        await Fans.ExecAsync("delete from fans.thread");
        Assert.Equal(0, await CountAsync("fans.translation where kind = 'thread'"));
    }

    [DbFact]
    public async Task Poll_answers_are_translated_with_their_thread_and_keep_their_votes()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        await fan.SubmitFormAsync("/en/community", new() { ["Title"] = "Your 2027 resolution?", ["Body"] = "Pick one", ["TopicKey"] = "music", ["SiteId"] = "" });
        await Fans.ExecAsync("update fans.thread set status = 'active'");
        await SetAsync(10, "thread");
        await RunAllAsync();
        Assert.Equal(7, Ai.Sent.Count);

        // A poll that already existed when the answers began to be translated: the thread is done once more, with them.
        await Fans.ExecAsync("insert into fans.poll_option (thread_id, position, label) select thread_id, n, l from fans.thread, (values (1, 'Save money'), (2, 'Learn Kreyòl')) v (n, l)");
        var id = (long)(await Fans.ScalarAsync("select thread_id from fans.thread"))!;
        var option = (long)(await Fans.ScalarAsync("select option_id from fans.poll_option where position = 2"))!;
        await Fans.ExecAsync("insert into fans.poll_vote (thread_id, member_id, option_id) select t.thread_id, t.member_id, @o from fans.thread t", ("o", option));
        Ai.Same = j => j.Lang == "en";
        var url = $"/fr/community/{id}/your-2027-resolution";
        Assert.DoesNotContain("[fr]", await Html(url));
        await RunAllAsync();
        Assert.Equal(14, Ai.Sent.Count);

        var page = await Html(url);
        Assert.Contains("lang=\"fr\">[fr] Save money", page);
        Assert.Contains("lang=\"fr\">[fr] Learn Kreyòl", page);
        Assert.Contains("<li>Save money</li>", page); // under "Read the original"
        Assert.Contains($"value=\"{option}\"", page);
        Assert.Equal(option, await Fans.ScalarAsync("select option_id from fans.poll_vote"));
        var english = await Html($"/en/community/{id}/your-2027-resolution");
        Assert.Contains("lang=\"\">Save money", english);
        Assert.DoesNotContain("[en]", english);

        // More votes don't send anything again; changed answers do.
        Assert.Equal(0, await RunAsync());
        await Fans.ExecAsync("update fans.poll_option set label = 'Travel' where position = 1");
        Assert.DoesNotContain("[fr]", await Html(url));
        await RunAllAsync();
        Assert.Contains("lang=\"fr\">[fr] Travel", await Html(url));
    }

    [DbFact]
    public async Task The_poll_answers_script_can_run_twice_and_be_undone()
    {
        var dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "database", "fans"))) dir = Path.GetDirectoryName(dir)!;
        async Task Run(string file) => await Fans.ExecAsync(await File.ReadAllTextAsync(Path.Combine(dir, "database", "fans", file)));
        await Run("042_poll_translation.sql");
        await Run("042_poll_translation.down.sql");
        Assert.Null(await Fans.ScalarAsync("select to_regprocedure('fans.fn_public_translation_answer_list(bigint[], text)')::text") as string);
        await Run("042_poll_translation.sql");
        await Run("042_poll_translation.sql");
        Assert.NotNull(await Fans.ScalarAsync("select to_regprocedure('fans.fn_public_translation_answer_list(bigint[], text)')::text") as string);
    }

    [DbFact]
    public async Task Stops_before_a_request_could_pass_the_monthly_limit_and_starts_again_next_month()
    {
        await SetAsync(0.05m, "news");
        (Ai.MaxUsd, Ai.Usd) = (0.01m, 0.01m);
        await RunAllAsync();
        Assert.Equal(5, Ai.Sent.Count);
        Assert.Equal(0.05m, await Fans.ScalarAsync("select sum(coalesce(actual_usd, reserved_usd)) from fans.translation_spend"));
        Assert.Equal(0, await CountAsync("fans.translation where status <> 'done'"));
        Assert.Contains("monthly limit", (string)(await Fans.ScalarAsync("select last_error from fans.translation_setting"))!);

        _factory.Time.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.True(await RunAsync() > 0);
    }

    [DbFact]
    public async Task A_request_without_an_answer_keeps_counting_in_full()
    {
        await SetAsync(0.03m, "news");
        Ai.Fails = _ => new HttpRequestException("connection lost");
        await RunAsync();
        Assert.Equal(3, Ai.Sent.Count);
        Assert.Equal(0, await RunAsync());
        Assert.Equal(3, Ai.Sent.Count);
    }

    [DbFact]
    public async Task No_credit_stops_the_run_costs_nothing_and_loses_no_text()
    {
        await SetAsync(10, "news");
        Ai.Fails = _ => new TranslationRefusedException("No credit left.", stopRun: true);
        await RunAsync();
        Assert.InRange(Ai.Sent.Count, 1, 3);
        Assert.Equal(0m, await Fans.ScalarAsync("select sum(coalesce(actual_usd, reserved_usd)) from fans.translation_spend"));
        Assert.Equal(0, await CountAsync("fans.translation"));
        Ai.Fails = _ => null;
        Assert.Equal(TranslationRunner.MaxPerRun, await RunAsync());
    }

    [DbFact]
    public async Task A_text_that_keeps_failing_is_given_up_after_three_tries()
    {
        await SetAsync(10, "artist");
        Ai.Fails = _ => new TranslationRefusedException("Refused this text.", stopRun: false);
        for (var i = 0; i < 6; i++)
        {
            await RunAsync();
            _factory.Time.Advance(TimeSpan.FromMinutes(11));
        }
        Assert.All(Ai.Sent.GroupBy(j => j.Lang), g => Assert.Equal(3, g.Count()));
    }

    [DbFact]
    public async Task An_original_edited_during_the_request_is_not_saved_with_the_old_text()
    {
        await SetAsync(10, "artist");
        Ai.Before = _ => Fans.ExecAsync("update public.tartist_localized set al_description = '<p>Edited</p>' where artist_id = 5 and al_lang = 'en'");
        await RunAsync();
        Assert.Equal(0, await CountAsync("public.tartist_localized where artist_id = 5 and al_description like '%born%'"));
    }

    [DbFact]
    public async Task Only_owners_see_the_page_and_can_switch_it_on()
    {
        async Task<HttpClient> SignIn(string who)
        {
            var c = _factory.Browser();
            await c.AdminSignInAsync(_factory, new() { ["email"] = $"{who}@example.com", ["password"] = $"{who}-pass-1" });
            return c;
        }
        Assert.Equal(HttpStatusCode.Redirect, (await (await SignIn("editor")).GetAsync("/admin/translations")).StatusCode);

        var owner = await SignIn("owner");
        var page = await (await owner.GetAsync("/admin/translations")).Content.ReadAsStringAsync();
        Assert.Contains("<h2>Off</h2>", page);
        Assert.Contains("value=\"10.00\"", page);
        await owner.SubmitFormAsync("/admin/translations", new() { ["enabled"] = "true", ["cap"] = "5000", ["kinds"] = "news" });
        Assert.Equal(false, await Fans.ScalarAsync("select enabled from fans.translation_setting"));
        await owner.SubmitFormAsync("/admin/translations", new() { ["enabled"] = "true", ["cap"] = "7.50", ["kinds"] = "news" });
        Assert.Equal("true 7.50 {news}", await Fans.ScalarAsync("select enabled || ' ' || monthly_cap_usd || ' ' || kinds::text from fans.translation_setting"));
        await RunAsync();
        page = await (await owner.GetAsync("/admin/translations")).Content.ReadAsStringAsync();
        Assert.Contains("<h2>On</h2>", page);
        Assert.Contains("(15 requests)", page);
        Assert.Contains("translation.settings", await (await owner.GetAsync("/admin/log")).Content.ReadAsStringAsync());
        await owner.SubmitFormAsync("/admin/translations", new() { ["cap"] = "7.50", ["kinds"] = "news" });
        Assert.Equal(0, await RunAsync());
    }
}
