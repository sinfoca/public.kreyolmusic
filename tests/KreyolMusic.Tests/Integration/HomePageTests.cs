using KreyolMusic.Core.Content;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

public sealed class HomePageTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [DbFact]
    public async Task The_home_page_is_a_dashboard_of_everything_on_the_site()
    {
        var html = await _factory.Browser().GetStringAsync("/en");
        Assert.Contains("class=\"hero-slider\"", html);
        Assert.Contains("class=\"culture-figures home-figures\"", html);
        foreach (var h in new[] { "Latest stories", "Explore the cultures", "Upcoming and happening now", "Fan playlists", "Business directory",
                     "From the community", "Be part of Kreyol Music" })
            Assert.Contains($">{h}</h2>", html);
        // Jump links match the sections.
        foreach (var id in new[] { "h-stories", "h-cultures", "h-events", "h-playlists", "h-business", "h-community" })
        {
            Assert.Contains($"href=\"#{id}\"", html);
            Assert.Contains($"id=\"{id}\"", html);
        }
        // Each culture is one click away, and the figures link to the full lists.
        Assert.Contains("href=\"/1/en\"", html);
        Assert.Contains("href=\"/5/en\"", html);
        foreach (var link in new[] { "/en/cultures", "/en/news", "/en/events", "/en/artists", "/en/shows", "/en/marketplace",
                     "/en/community", "/en/account/events/edit", "/en/account/stores/edit" })
            Assert.Contains($"href=\"{link}\"", html);
        Assert.Contains("Have an upcoming event? Add it", html);
        Assert.Contains("Join the conversation", html);
        // Nobody has an approved playlist yet: the row invites fans to make one. The menu has the list under Music.
        Assert.Contains("name your playlist and share it", html);
        Assert.Contains("href=\"/en/account/playlists/edit\"", html);
        Assert.Contains("<li><a href=\"/en/playlists\">Fan playlists</a></li>", html);
    }

    [DbFact]
    public async Task The_footer_has_link_groups_cultures_contact_and_languages()
    {
        var client = _factory.Browser();
        var html = await client.GetStringAsync("/en/events");
        var footer = html[html.IndexOf("<footer class=\"site-footer\"", StringComparison.Ordinal)..];
        foreach (var h in new[] { "Music", "Explore", "Community", "Cultures" })
            Assert.Contains($">{h}</h2>", footer);
        foreach (var link in new[] { "/en/music", "/en/artists", "/en/playlists", "/en/radio", "/en/shows", "/en/news", "/en/events",
                     "/en/marketplace", "/en/store", "/en/search", "/en/community", "/en/account/events/edit", "/en/account/stores/edit",
                     "/en/contributors", "/en/sign-in", "/en/about", "/1/en", "/fr/events", "mailto:administration@kreyolmusic.com" })
            Assert.Contains($"href=\"{link}\"", footer);
        Assert.Contains("https://www.youtube.com/@KreyolMusic", footer);
        Assert.Contains("https://apps.apple.com/", footer);
        Assert.Contains(">Kontakte nou</a>", await client.GetStringAsync("/ht/events"));
    }

    [DbTheory]
    // hero_date, hero_date_end, the day, shown?
    [InlineData("2027-12-30", null, "2026-12-30", true)]          // any year
    [InlineData("2027-12-30", null, "2026-12-31", false)]
    [InlineData("1990-12-30", "1991-01-02", "2027-01-02", true)]  // over New Year
    [InlineData("1990-12-30", "1991-01-02", "2026-12-31", true)]
    [InlineData("1990-12-30", "1991-01-02", "2027-01-03", false)]
    [InlineData("2024-02-29", null, "2027-02-28", true)]          // no 29 February
    [InlineData("2024-02-29", null, "2028-02-29", true)]
    [InlineData("2026-05-10", "2026-05-01", "2027-05-10", true)]  // an end before the start is ignored
    [InlineData("2026-05-10", "2026-05-01", "2027-05-05", false)]
    public async Task Hero_dates_come_back_every_year(string from, string? to, string day, bool shown)
    {
        await RunAsync($"update public.tnews set hero_date = '{from}', hero_date_end = {(to is null ? "null" : $"'{to}'")} where news_id = 1700");
        var today = await _factory.Services.GetRequiredService<IHeroRepository>().GetTodayAsync("en", DateOnly.Parse(day));
        Assert.Equal(shown, today.Articles.Any(a => a.Article.NewsId == 1700));
    }

    [DbFact]
    public async Task Shows_do_not_come_back_every_year_but_history_does()
    {
        await RunAsync("""
            update public.tevent set hero_date = '2026-12-10', hero_date_end = '2026-12-12', object_category = 'show' where event_id = 65;
            update public.tnews set hero_date = '2026-12-11' where news_id = 1600;
            """);
        var hero = _factory.Services.GetRequiredService<IHeroRepository>();
        Assert.Contains((await hero.GetTodayAsync("en", new(2026, 12, 12))).Events, e => e.EventId == 65);
        Assert.DoesNotContain((await hero.GetTodayAsync("en", new(2027, 12, 12))).Events, e => e.EventId == 65);
        // Pending articles stay out.
        Assert.Empty((await hero.GetTodayAsync("en", new(2026, 12, 11))).Articles);
        // A historical event without a hero date shows on its own day.
        await RunAsync("update public.tevent set hero_date = null, object_category = 'historical', event_date_start = '1953-12-22' where event_id = 65");
        Assert.Contains((await hero.GetTodayAsync("fr", new(2030, 12, 22))).Events, e => e.EventId == 65);
    }

    [DbFact]
    public async Task The_hero_leads_with_todays_article()
    {
        await RunAsync("update public.tnews set hero_date = '2027-12-21' where news_id = 1700");
        var html = await _factory.Browser().GetStringAsync("/en");
        var hero = html[html.IndexOf("class=\"hero-slider\"", StringComparison.Ordinal)..html.IndexOf("class=\"home-cards\"", StringComparison.Ordinal)];
        Assert.Contains("Today&#x27;s pick", hero);
        Assert.Contains("/en/news/1700/", hero);
        // Not again in the list below.
        Assert.DoesNotContain("/en/news/1700/", html[html.IndexOf("class=\"home-cards\"", StringComparison.Ordinal)..]);

        // 9 pm on the 20th in Montréal is already the 21st in UTC: the hero follows Montréal.
        _factory.Time.SetUtcNow(new DateTimeOffset(2027, 12, 21, 2, 0, 0, TimeSpan.Zero));
        Assert.DoesNotContain("Today&#x27;s pick", await _factory.Browser().GetStringAsync("/en"));
    }

    private static async Task RunAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
