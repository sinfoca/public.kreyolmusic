using System.Net;

namespace KreyolMusic.Tests.Integration;

/// <summary>Community topics: one per thread, filters by topic and culture, and the admins' list.</summary>
public sealed class TopicTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _fan = null!;
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        _anon = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    private async Task PostAsync(string title, string? topic, string? siteId = null)
    {
        var r = await _fan.SubmitFormAsync("/en/community", new() { ["Title"] = title, ["Body"] = "b", ["TopicKey"] = topic ?? "", ["SiteId"] = siteId ?? "" });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
    }

    private static Task ActivateAllAsync() =>
        Fans.ScalarAsync("with u as (update fans.thread set status = 'active' returning 1) select count(*) from u");

    [DbFact]
    public async Task Topic_and_culture_filters_work_apart_and_together()
    {
        await PostAsync("Griot recipe", "food", "1");
        await PostAsync("Bouyon recipe", "food", "5");
        await PostAsync("Konpa in Haiti", "music", "1");
        await ActivateAllAsync();

        var all = await Html(_anon, "/en/community");
        Assert.All(new[] { "Griot recipe", "Bouyon recipe", "Konpa in Haiti" }, t => Assert.Contains(t, all));
        Assert.Contains("<span class=\"tag topic\">Food and recipes</span>", all);

        var food = await Html(_anon, "/en/community?topic=food");
        Assert.Contains("Griot recipe", food);
        Assert.Contains("Bouyon recipe", food);
        Assert.DoesNotContain("Konpa in Haiti", food);
        Assert.Contains("Food and recipes | Community | Kreyol Music", food);
        Assert.Contains("hreflang=\"fr\"", food);
        Assert.Contains("/fr/community?topic=food", food);

        var haiti = await Html(_anon, "/en/community?culture=1");
        Assert.Contains("Griot recipe", haiti);
        Assert.Contains("Konpa in Haiti", haiti);
        Assert.DoesNotContain("Bouyon recipe", haiti);
        Assert.Contains("/en/community?topic=food&culture=1", haiti); // the topic links keep the culture

        var both = await Html(_anon, "/en/community?topic=food&culture=1");
        Assert.Contains("Griot recipe", both);
        Assert.DoesNotContain("Bouyon recipe", both);
        Assert.DoesNotContain("Konpa in Haiti", both);

        Assert.Contains("No threads here yet", await Html(_anon, "/en/community?topic=travel"));
        Assert.Contains("Konpa in Haiti", await Html(_anon, "/en/community?topic=nonsense&culture=999"));
    }

    [DbFact]
    public async Task Older_threads_link_keeps_the_filters_and_opens_the_next_page()
    {
        await PostAsync("Oldest food thread", "food");
        await Fans.ScalarAsync("""
            with i as (insert into fans.thread (member_id, topic_key, title, body, status, created_at)
                select member_id, 'food', 'Food thread ' || n, 'b', 'active', now() + interval '1 day'
                from fans.member, generate_series(1, 30) n where email = 'fan@example.com' returning 1)
            select count(*) from i
            """);
        await ActivateAllAsync();
        var first = await Html(_anon, "/en/community?topic=food");
        Assert.DoesNotContain("Oldest food thread", first);
        var next = System.Text.RegularExpressions.Regex.Match(first, "href=\"([^\"]+)\">Older threads").Groups[1].Value;
        Assert.StartsWith("/en/community?topic=food&", next);
        var second = await Html(_anon, next);
        Assert.Contains("Oldest food thread", second);
        Assert.DoesNotContain("Food thread 7<", second);
    }

    [DbFact]
    public async Task A_thread_needs_a_topic_from_the_list()
    {
        foreach (var topic in new[] { "", "nonsense" })
        {
            var r = await _fan.SubmitFormAsync("/en/community", new() { ["Title"] = "My thread", ["Body"] = "kept text", ["TopicKey"] = topic });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var html = await r.Content.ReadAsStringAsync();
            Assert.Contains("Please choose a topic", html);
            Assert.Contains("kept text", html);
        }
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.thread"));
    }

    [DbFact]
    public async Task Topic_names_follow_the_page_language()
    {
        await PostAsync("Griot recipe", "food");
        Assert.Contains("Manje ak resèt", await Html(_anon, "/ht/community"));
        Assert.Contains("料理とレシピ", await Html(_anon, "/ja/community"));
        Assert.Contains("href=\"/fr/community?topic=food\">Cuisine et recettes</a>", await Html(_fan, "/fr/community/1/griot-recipe"));
    }

    [DbFact]
    public async Task Threads_from_before_topics_still_show()
    {
        await PostAsync("An early thread", "help");
        await Fans.ScalarAsync("with u as (update fans.thread set topic_key = null, status = 'active' returning 1) select count(*) from u");
        Assert.Contains("An early thread", await Html(_anon, "/en/community"));
        Assert.Contains("An early thread", await Html(_anon, "/en/community/1/an-early-thread"));
        Assert.DoesNotContain("An early thread", await Html(_anon, "/en/community?topic=help"));
    }

    [DbFact]
    public async Task Admins_add_rename_and_hide_topics()
    {
        const string page = "/admin/community/topics";
        var admin = _factory.Browser();
        await admin.SubmitFormAsync("/admin/sign-in", new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1" });

        await admin.SubmitFormAsync(page, new() { ["key"] = "", ["names[en]"] = "Film and TV", ["names[fr]"] = "Films et télé", ["sortOrder"] = "5", ["isActive"] = "true" });
        var fr = await Html(_anon, "/fr/community");
        Assert.True(fr.IndexOf("topic=film-and-tv", StringComparison.Ordinal) is > 0 and var i && i < fr.IndexOf("topic=music", StringComparison.Ordinal));
        Assert.Contains("Films et télé", fr);
        Assert.Contains("Film and TV", await Html(_anon, "/ht/community")); // no Kreyòl name yet: English

        await admin.SubmitFormAsync(page, new() { ["key"] = "", ["names[en]"] = "Film and TV", ["sortOrder"] = "5", ["isActive"] = "true" });
        Assert.Contains("already a topic", await Html(admin, page));

        // Hidden: not offered or filterable any more, but its threads stay and keep the label.
        await PostAsync("Best films", "film-and-tv");
        await ActivateAllAsync();
        await admin.SubmitFormAsync(page, new() { ["key"] = "film-and-tv", ["names[en]"] = "Movies", ["sortOrder"] = "5" });
        var html = await Html(_anon, "/en/community");
        Assert.DoesNotContain("topic=film-and-tv", html);
        Assert.Contains("Best films", html);
        Assert.Contains(">Movies</span>", html);
        Assert.Equal("topic.edit", await Fans.ScalarAsync("select action from fans.admin_log order by log_id desc limit 1"));
    }
}
