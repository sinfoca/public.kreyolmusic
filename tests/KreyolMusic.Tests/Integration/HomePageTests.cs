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
    public async Task The_home_page_has_something_for_today_and_a_way_to_every_service()
    {
        var html = await _factory.Browser().GetStringAsync("/en");
        Assert.Contains("class=\"hero-slider\"", html);
        Assert.Contains("Today <time datetime=\"2026-12-21\">21 December</time></h2>", html);
        Assert.Contains("Song of the day", html);
        Assert.Contains("data-video=\"", html);
        // Jump links match the sections.
        foreach (var (id, title) in new[] { ("h-you", "For you"), ("h-listen", "Listen"), ("h-services", "Services"), ("h-explore", "Explore") })
        {
            Assert.Contains($"href=\"#{id}\"", html);
            Assert.Contains($"id=\"{id}\">{title}</h2>", html);
        }
        Assert.Contains("href=\"#h-week\"", html);
        Assert.Contains("id=\"h-week\"", html);
        // The radio plays on the page, and each culture is one click away.
        Assert.Contains("data-radio", html);
        Assert.Contains("href=\"/1/en\"", html);
        Assert.Contains("href=\"/5/en\"", html);
        foreach (var link in new[] { "/en/news", "/en/events", "/en/music", "/en/radio", "/en/store", "/en/marketplace", "/en/community",
                     "/en/sign-in", "/en/account/events/edit", "/en/account/stores/edit" })
            Assert.Contains($"href=\"{link}\"", html);
        // Nobody has an approved playlist yet: the row invites fans to make one. The menu has the list under Music.
        Assert.Contains("name your playlist and share it", html);
        Assert.Contains("href=\"/en/account/playlists/edit\"", html);
        Assert.Contains("<li><a href=\"/en/playlists\">Fan playlists</a></li>", html);
        foreach (var lang in new[] { "fr", "ht", "es", "pt", "zh", "ja" })
            Assert.DoesNotContain("Song of the day", await _factory.Browser().GetStringAsync("/" + lang));
    }

    [DbFact]
    public async Task The_song_of_the_day_changes_at_midnight_in_Montreal()
    {
        async Task<string> Songs()
        {
            var html = await _factory.Browser().GetStringAsync("/en");
            return html[html.IndexOf("home-today", StringComparison.Ordinal)..html.IndexOf("home-jump", StringComparison.Ordinal)];
        }
        var first = await Songs();
        Assert.Equal(first, await Songs());
        var seen = new HashSet<string>();
        for (var day = 1; day <= 12; day++)
        {
            _factory.Time.SetUtcNow(new DateTimeOffset(2027, 1, day, 12, 0, 0, TimeSpan.Zero));
            var html = await Songs();
            var at = html.IndexOf("data-video=", StringComparison.Ordinal);
            seen.Add(html[at..(at + 24)]);
        }
        Assert.True(seen.Count > 1);
    }

    [DbFact]
    public async Task The_question_of_the_week_is_on_the_home_page()
    {
        Assert.DoesNotContain("Question of the week", await _factory.Browser().GetStringAsync("/en"));
        await Fans.SignUpAsync(_factory, "ana@example.com", "Ana");
        await RunAsync("""
            with t as (insert into fans.thread (member_id, title, body, status)
                       select member_id, 'Which song makes you dance?', 'Tell us <b>why</b>.', 'active' from fans.member limit 1 returning thread_id)
            insert into fans.weekly_question (thread_id) select thread_id from t
            """);
        var html = await _factory.Browser().GetStringAsync("/en");
        Assert.Contains("Question of the week", html);
        Assert.Contains("Which song makes you dance?", html);
        Assert.Contains("Tell us &lt;b&gt;why&lt;/b&gt;.", html);
    }

    [DbFact]
    public async Task For_you_invites_until_the_fan_follows_someone()
    {
        const string invite = "Follow artists and cultures you love.";
        Assert.Contains(invite, await _factory.Browser().GetStringAsync("/en"));
        var fan = await Fans.SignUpAsync(_factory, "ana@example.com", "Ana");
        var html = await fan.GetStringAsync("/en");
        Assert.Contains(invite, html);
        Assert.Contains("Find artists", html);

        await RunAsync("delete from fans.alert_item; insert into fans.site_follow (member_id, site_id) select member_id, 1 from fans.member");
        html = await fan.GetStringAsync("/en");
        Assert.DoesNotContain(invite, html);
        Assert.Contains("Nothing new in the last 30 days.", html);

        await _factory.Services.GetRequiredService<KreyolMusic.Core.Alerts.IAlertStore>().ScanAsync(_factory.Time.GetUtcNow().AddHours(-1));
        html = await fan.GetStringAsync("/en");
        Assert.DoesNotContain("Nothing new in the last 30 days.", html);
        Assert.Contains("class=\"account-feed\"", html);
    }

    [DbFact]
    public async Task Fans_say_they_are_going_from_the_home_page()
    {
        await RunAsync("update public.tevent set object_category = 'show', event_date_start = '2026-12-23', event_date_end = null, hero_date = null where event_id = 65");
        var html = await _factory.Browser().GetStringAsync("/en");
        Assert.Contains("id=\"h-week\">This week</h2>", html);
        Assert.Contains("href=\"/en/events/65/going\"", html);
        var fan = await Fans.SignUpAsync(_factory, "ana@example.com", "Ana");
        Assert.Contains("action=\"/en/events/65/going\"", await fan.GetStringAsync("/en"));
        await RunAsync("insert into fans.event_going (member_id, event_id) select member_id, 65 from fans.member");
        html = await fan.GetStringAsync("/en");
        Assert.DoesNotContain("action=\"/en/events/65/going\"", html);
        Assert.Contains("1 fan is going", html);

        // Nothing in the next seven days: the first ones after.
        await RunAsync("update public.tevent set event_date_start = '2026-12-28', event_date_end = null where object_category <> 'historical'");
        Assert.Contains("id=\"h-week\">Upcoming and happening now</h2>", await fan.GetStringAsync("/en"));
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
                     "/en/contributors", "/en/sign-in", "/en/about", "/en/terms-of-use", "/en/user-agreements", "/en/privacy-policy", "/1/en", "/fr/events", "mailto:administration@kreyolmusic.com" })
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
    public async Task Every_event_comes_back_each_year_on_its_hero_dates()
    {
        await RunAsync("""
            update public.tevent set hero_date = '2026-12-10', hero_date_end = '2026-12-12', object_category = 'show' where event_id = 65;
            update public.tnews set hero_date = '2026-12-11' where news_id = 1600;
            """);
        var hero = _factory.Services.GetRequiredService<IHeroRepository>();
        Assert.Contains((await hero.GetTodayAsync("en", new(2026, 12, 12))).Events, e => e.EventId == 65);
        Assert.Contains((await hero.GetTodayAsync("en", new(2027, 12, 12))).Events, e => e.EventId == 65);
        Assert.DoesNotContain((await hero.GetTodayAsync("en", new(2027, 12, 13))).Events, e => e.EventId == 65);
        // Last year's show says when it was, and isn't called today's.
        _factory.Time.SetUtcNow(new DateTimeOffset(2027, 12, 12, 17, 0, 0, TimeSpan.Zero));
        var html = await _factory.Browser().GetStringAsync("/en");
        var slider = html[html.IndexOf("class=\"hero-slider\"", StringComparison.Ordinal)..html.IndexOf("class=\"home-today\"", StringComparison.Ordinal)];
        Assert.Contains("On this day", slider);
        Assert.Contains("9 December, 2026", slider);
        // Over New Year.
        await RunAsync("update public.tevent set hero_date = '2026-12-30', hero_date_end = '2027-01-02' where event_id = 65");
        Assert.Contains((await hero.GetTodayAsync("en", new(2029, 1, 1))).Events, e => e.EventId == 65);
        Assert.DoesNotContain((await hero.GetTodayAsync("en", new(2029, 1, 3))).Events, e => e.EventId == 65);
        // Pending articles stay out.
        Assert.Empty((await hero.GetTodayAsync("en", new(2026, 12, 11))).Articles);
        // History comes back every year, but nothing shows without a hero date.
        await RunAsync("update public.tevent set hero_date = '1953-12-22', hero_date_end = null, object_category = 'historical', event_date_start = '1953-12-22' where event_id = 65");
        Assert.Contains((await hero.GetTodayAsync("fr", new(2030, 12, 22))).Events, e => e.EventId == 65);
        await RunAsync("update public.tevent set hero_date = null where event_id = 65");
        Assert.DoesNotContain((await hero.GetTodayAsync("fr", new(2030, 12, 22))).Events, e => e.EventId == 65);
    }

    [DbFact]
    public async Task An_article_dated_for_another_day_does_not_fill_the_hero()
    {
        var hero = _factory.Services.GetRequiredService<IHeroRepository>();
        await RunAsync("update public.tnews set hero_date = null where news_id in (1700, 1600)");
        var fillers = await hero.GetFillersAsync("fr", 60);
        Assert.Contains(fillers, a => a.NewsId == 1700);
        Assert.DoesNotContain(fillers, a => a.NewsId == 1600); // still waits for review
        await RunAsync("update public.tnews set hero_date = '2026-03-03'");
        Assert.Empty(await hero.GetFillersAsync("fr", 60));
        Assert.DoesNotContain("A story to discover", await _factory.Browser().GetStringAsync("/en"));
    }

    [DbFact]
    public async Task The_hero_leads_with_todays_article()
    {
        await RunAsync("update public.tnews set hero_date = '2027-12-21' where news_id = 1700");
        var html = await _factory.Browser().GetStringAsync("/en");
        var hero = html[html.IndexOf("class=\"hero-slider\"", StringComparison.Ordinal)..html.IndexOf("class=\"home-today\"", StringComparison.Ordinal)];
        Assert.Contains("Today&#x27;s pick", hero);
        Assert.Contains("/en/news/1700/", hero);
        // Not again in the list below.
        Assert.DoesNotContain("/en/news/1700/", html[html.IndexOf("class=\"home-today\"", StringComparison.Ordinal)..]);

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
