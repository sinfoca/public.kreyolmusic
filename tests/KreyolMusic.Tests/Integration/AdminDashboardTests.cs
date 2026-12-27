using System.Net;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminDashboardTests : IAsyncLifetime
{
    private const string Makaya = "/en/news/1538/makaya-the-sacred-power-of-leaves";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var client = _factory.Browser();
        var r = await client.SubmitFormAsync("/admin/sign-in", new() { ["email"] = email, ["password"] = password });
        Assert.Equal("/admin", r.Location());
        return client;
    }

    private async Task<HttpStatusCode> VisitAsync(string agent, HttpMethod? method = null)
    {
        var req = new HttpRequestMessage(method ?? HttpMethod.Get, Makaya);
        req.Headers.TryAddWithoutValidation("User-Agent", agent);
        return (await _factory.Browser().SendAsync(req)).StatusCode;
    }

    private static async Task<long> ViewsAsync()
    {
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("select coalesce(sum(views), 0) from fans.article_view where news_id = 1538", conn);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    [DbFact]
    public async Task Article_views_are_counted_for_people_but_not_robots()
    {
        const string browser = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0 Safari/537.36";
        Assert.Equal(HttpStatusCode.OK, await VisitAsync(browser));
        Assert.Equal(HttpStatusCode.OK, await VisitAsync(browser));
        Assert.Equal(HttpStatusCode.OK, await VisitAsync("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)"));
        Assert.Equal(HttpStatusCode.OK, await VisitAsync("facebookexternalhit/1.1"));
        await VisitAsync(browser, HttpMethod.Head);
        Assert.Equal(2, await ViewsAsync());

        var home = await (await SignInAsync("owner@example.com", "owner-pass-1")).GetStringAsync("/admin");
        Assert.Contains("<h2>Most read this week</h2>", home);
        Assert.Contains("Makaya: The Sacred Power of Leaves</a>", home);
        Assert.Contains("2 views", home);
        Assert.Contains("<h2>Article views</h2>", home);
        Assert.Contains("<strong>2</strong> views", home);
    }

    [DbFact]
    public async Task Owners_see_fans_gaps_events_and_trials()
    {
        await Fans.SignUpAsync(_factory, "fan@example.com", "Fan");
        var home = await (await SignInAsync("owner@example.com", "owner-pass-1")).GetStringAsync("/admin");
        foreach (var h in new[] { "Fan sign-ups", "Articles to complete", "Coming up", "Free trials ending" })
            Assert.Contains($"<h2>{h}</h2>", home);
        Assert.Contains("<strong>1</strong><span>Fans signed up</span>", home);
        Assert.Contains("<strong>1</strong> sign-ups", home);
        Assert.Contains("missing a translation", home);
        Assert.Contains("Show the numbers", home);
    }

    [DbFact]
    public async Task Section_admins_only_see_their_figures()
    {
        // The editor manages News and Community: no business trials, but fans (community) and articles.
        var home = await (await SignInAsync("editor@example.com", "editor-pass-1")).GetStringAsync("/admin");
        Assert.Contains("<h2>Fan sign-ups</h2>", home);
        Assert.Contains("<h2>Most read this week</h2>", home);
        Assert.DoesNotContain("<h2>Free trials ending</h2>", home);
    }

    [DbFact]
    public async Task Articles_without_a_culture_do_not_break_the_lists()
    {
        await Fans.ScalarAsync("""
            insert into public.tnews (news_id, site_id, news_status, review_status, created_at) values (4999, null, 'pending', 'pending', now());
            insert into public.tnews_localized (news_id, nl_lang, nl_title, is_original_text) values (4999, 'en', 'No culture yet', true);
            select 1
            """);
        var owner = await SignInAsync("owner@example.com", "owner-pass-1");
        var home = await owner.GetStringAsync("/admin");
        Assert.DoesNotContain("could not be loaded", home);
        Assert.Contains("No culture yet</a>", home);
        Assert.Contains("No culture yet", await owner.GetStringAsync("/admin/articles?state=pending"));
    }
}
