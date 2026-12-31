using System.Net;
using KreyolMusic.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace KreyolMusic.Tests.Integration;

/// <summary>Following a culture, what is new, and the two emails fans can ask for. The test clock starts on Monday
/// 21 December 2026, 7 am Eastern. No test reaches the email service: the factory keeps every message.</summary>
public sealed class FanEmailTests : IAsyncLifetime
{
    private const string Haiti = "/1/en";
    private const string Woklo = "/en/artists/7/woklo";
    private const string Emails = "/en/account/emails";
    private const string Address = "PO Box 12, Toronto, ON M5V 1A1, Canada";
    private const string OwnerId = "00000000-0000-0000-0000-000000000001";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _fan = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        _factory.Email.Sent.Clear();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static Task OpenAsync(int cap = 80) => Fans.ExecAsync(
        $"update fans.email_setting set enabled = true, mailing_address = '{Address}', daily_cap = {cap}");

    private static Task<HttpResponseMessage> FollowAsync(HttpClient c, string page = Haiti, bool follow = true) =>
        c.SubmitFormAsync(page, new() { ["follow"] = follow ? "true" : "false" }, page == Haiti ? "/1/en/follow" : "/en/artists/7/follow");

    private static Task<HttpResponseMessage> AskAsync(HttpClient c, string list, bool on = true) =>
        c.SubmitFormAsync(Emails, new() { ["list"] = list, ["on"] = on ? "true" : "false" });

    private static Task PublishAsync(long id, string title, int site = 1, string? summary = null) => Fans.ExecAsync(
        $"insert into public.tnews (news_id, site_id, news_status, review_status, article_subcategory_id, published_at) values ({id}, {site}, 'published', 'published', 4, '2026-12-21');" +
        $"insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_short_description, is_original_text) values ({id}, 'en', @t, @s, true)",
        ("t", title), ("s", summary ?? ""));

    private async Task<int> RunAtAsync(int day, int hourUtc, int minute = 0)
    {
        _factory.Time.SetUtcNow(new(2026, 12, day, hourUtc, minute, 0, TimeSpan.Zero));
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FanEmails>().RunAsync();
    }

    [DbFact]
    public async Task A_fan_follows_a_culture_and_sees_what_is_new()
    {
        Assert.Contains("0 followers", await _fan.GetStringAsync(Haiti));
        var anon = _factory.Browser();
        Assert.Equal("/en/sign-in?returnUrl=%2F1%2Fen%2Ffollow", (await FollowAsync(anon)).Location());
        Assert.Equal(Haiti + "#follow", (await FollowAsync(_fan)).Location());
        Assert.Equal(Haiti + "#follow", (await _fan.GetAsync("/1/en/follow")).Location());
        var html = await _fan.GetStringAsync(Haiti);
        Assert.Contains("✓ Following", html);
        Assert.Contains("1 follower", html);
        Assert.DoesNotContain("email-ask", html); // emails are switched off
        Assert.Equal(HttpStatusCode.NotFound, (await _fan.SubmitFormAsync(Haiti, new() { ["follow"] = "true" }, "/12/en/follow")).StatusCode);

        await PublishAsync(1800, "Kanaval opens");
        await PublishAsync(1801, "Roseau market", site: 5);
        Assert.Equal(0, await RunAtAsync(21, 15)); // notes what is new, sends nothing
        html = await _fan.GetStringAsync("/en/account");
        Assert.Contains("href=\"/en/news/1800/kanaval-opens\"", html);
        Assert.DoesNotContain("Roseau market", html);
        Assert.Contains("href=\"/1/en\"", html);
        var data = await _fan.GetStringAsync("/en/account/data");
        Assert.Contains("cultures_followed", data);

        await FollowAsync(_fan, follow: false);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.site_follow"));
        Assert.Empty(_factory.Email.Sent);
    }

    [DbFact]
    public async Task Nobody_is_asked_or_written_to_until_an_owner_adds_an_address_and_switches_on()
    {
        Assert.Contains("We don’t send these emails yet", await _fan.GetStringAsync(Emails));
        await _fan.SubmitFormAsync("/en/account", new() { ["list"] = "alerts", ["on"] = "true" }, Emails);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.email_consent"));

        Assert.Equal("invalid", await Fans.ScalarAsync($"select fans.fn_public_email_setting_save('{OwnerId}', true, ' ', 80, now())"));
        Assert.Equal("not_allowed", await Fans.ScalarAsync($"select fans.fn_public_email_setting_save('00000000-0000-0000-0000-000000000006', true, '{Address}', 80, now())"));

        var owner = _factory.Browser();
        await owner.AdminSignInAsync(_factory, new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1" });
        _factory.Email.Sent.Clear(); // the notice that two-factor was set up
        await owner.SubmitFormAsync("/admin/emails", new() { ["enabled"] = "true", ["address"] = "", ["cap"] = "80" });
        Assert.Contains("Not saved", await owner.GetStringAsync("/admin/emails"));
        await owner.SubmitFormAsync("/admin/emails", new() { ["enabled"] = "true", ["address"] = Address, ["cap"] = "80" });
        Assert.Contains("Fans can now ask", await owner.GetStringAsync("/admin/emails"));
        Assert.Equal("on, 80 a day", await Fans.ScalarAsync("select detail from fans.admin_log where action = 'email.settings'"));

        // The sample goes to the owner only.
        await PublishAsync(1800, "Kanaval opens");
        await RunAtAsync(21, 15);
        foreach (var list in new[] { "weekly", "alerts" })
            await owner.SubmitFormAsync("/admin/emails", new() { ["list"] = list }, "/admin/emails?handler=sample");
        Assert.Equal(2, _factory.Email.Sent.Count);
        Assert.All(_factory.Email.Sent, m => Assert.Equal("owner@example.com", m.To));
        Assert.All(_factory.Email.Sent, m => Assert.StartsWith("[Sample] ", m.Subject));
        Assert.All(_factory.Email.Sent, m => Assert.Contains("/en/news/1800/kanaval-opens", m.Text));
    }

    [DbFact]
    public async Task Alerts_go_once_a_day_to_fans_who_asked_about_what_they_follow()
    {
        await OpenAsync();
        await FollowAsync(_fan);
        var html = await _fan.GetStringAsync(Haiti);
        Assert.Contains("Yes, email me", html);
        Assert.Contains(Address, WebUtility.HtmlDecode(html));
        var quiet = await Fans.SignUpAsync(_factory, "quiet@example.com", "No Mail");
        await FollowAsync(quiet);
        _factory.Email.Sent.Clear();

        Assert.Equal(Emails, (await AskAsync(_fan, "alerts")).Location());
        Assert.DoesNotContain("Yes, email me", await _fan.GetStringAsync(Haiti));
        Assert.Contains(Address, (string)(await Fans.ScalarAsync("select wording from fans.email_consent where agreed and list = 'alerts'"))!);

        await PublishAsync(1800, "Kanaval opens");
        await PublishAsync(1801, "Roseau market", site: 5);
        await RunAtAsync(21, 13);
        Assert.Equal(0, await RunAtAsync(21, 15)); // asked today: the first one comes tomorrow
        Assert.Equal(0, await RunAtAsync(22, 13)); // 8 am in Toronto
        Assert.Equal(1, await RunAtAsync(22, 14));
        var m = Assert.Single(_factory.Email.Sent);
        Assert.Equal(("fan@example.com", "New from Haiti: Kanaval opens"), (m.To, m.Subject));
        Assert.Contains("/en/news/1800/kanaval-opens", m.Text);
        Assert.DoesNotContain("Roseau", m.Text);
        Assert.Contains(Address, m.Text);
        Assert.Contains(Address, WebUtility.HtmlDecode(m.Html));
        Assert.Contains("/en/email/stop/", m.UnsubscribeUrl);

        // Only once, and at most one a day.
        await PublishAsync(1802, "Second story");
        Assert.Equal(0, await RunAtAsync(22, 18));
        Assert.Equal(1, await RunAtAsync(23, 15));
        Assert.DoesNotContain("Kanaval", _factory.Email.Sent[^1].Text);
        Assert.Equal(0, await RunAtAsync(24, 15)); // nothing new

        // A story taken down and published again isn't news.
        await Fans.ExecAsync("update public.tnews set news_status = 'pending' where news_id = 1802");
        await RunAtAsync(24, 16);
        await Fans.ExecAsync("update public.tnews set news_status = 'published' where news_id = 1802");
        Assert.Equal(0, await RunAtAsync(25, 15));
    }

    [DbFact]
    public async Task Artist_alerts_cover_songs_events_and_stories_that_name_them_but_nothing_from_before_the_follow()
    {
        await OpenAsync();
        await AskAsync(_fan, "alerts");
        await Fans.ExecAsync("update public.tartist set artist_name = 'Woklo Star' where artist_id = 7");
        await PublishAsync(1700 + 99, "Woklo Star, the early years");
        await RunAtAsync(21, 13);
        _factory.Time.SetUtcNow(new(2026, 12, 21, 16, 0, 0, TimeSpan.Zero));
        await Fans.ExecAsync("insert into fans.artist_follow (member_id, artist_id, created_at) select member_id, 7, '2026-12-21 16:00+00' from fans.member");

        // A pending release written weeks ago goes live today, with two songs by the artist.
        await Fans.ExecAsync("""
            insert into public.trelease (release_id, site_id, release_status, release_title, label_id, created_at) values (300, 1, 'pe', 'Weekend Lobey', 1, '2026-11-17');
            insert into public.ttrack (track_id, release_id, track_title, track_status, created_at) values (2000, 300, 'Lobey', 'ac', '2026-11-17'), (2001, 300, 'Lobey (remix)', 'ac', '2026-11-17');
            insert into public.ttrackartist (track_id, artist_id) values (2000, 7), (2001, 7);
            """);
        await RunAtAsync(21, 17);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.alert_item where kind = 'song' and item_id = 2000"));
        await Fans.ExecAsync("""
            update public.trelease set release_status = 'ac' where release_id = 300;
            insert into public.tevent (event_id, site_id, event_status, review_status, event_date_start, object_category) values
              (80, 0, 'ac', 'published', '2027-01-09', 'show'), (81, 0, 'ac', 'published', '2026-12-01', 'show');
            insert into public.tevent_localized (event_id, el_lang, el_title, is_original_version) values
              (80, 'en', 'Woklo Star live', true), (81, 'en', 'Woklo Star last month', true);
            """);
        await PublishAsync(1810, "Backstage", summary: "An evening with Wokló Star.");
        await RunAtAsync(21, 18);
        Assert.Equal(1, await RunAtAsync(22, 14));
        var m = Assert.Single(_factory.Email.Sent);
        Assert.Equal("New from Woklo Star: Weekend Lobey, and 2 more", m.Subject);
        Assert.Contains("/en/music/releases/300/weekend-lobey", m.Text);
        Assert.Contains("2 songs", m.Text);
        Assert.Contains("/en/events/80/woklo-star-live", m.Text);
        Assert.Contains("/en/news/1810/backstage", m.Text);
        Assert.DoesNotContain("early years", m.Text);
        Assert.DoesNotContain("last month", m.Text);
    }

    [DbFact]
    public async Task The_weekly_email_goes_on_friday_in_the_fans_language()
    {
        await OpenAsync();
        await AskAsync(_fan, "weekly");
        await Fans.ExecAsync("update fans.member set lang = 'fr'");
        for (var i = 0; i < 6; i++) await PublishAsync(1820 + i, $"Recipe {i}");
        Assert.Equal(0, await RunAtAsync(24, 15)); // Thursday
        Assert.Equal(1, await RunAtAsync(25, 14)); // Friday, 9 am
        Assert.Equal(0, await RunAtAsync(26, 15));
        var m = Assert.Single(_factory.Email.Sent);
        Assert.Equal("Cette semaine sur Kreyol Music", m.Subject);
        Assert.Contains("/fr/events/70/emission-kilti-lakay", m.Text);
        Assert.Contains("/fr/email/stop/", m.Text);
        Assert.Equal(2, m.Text.Split("Recipe ").Length - 1); // two per culture
    }

    [DbFact]
    public async Task Unsubscribing_needs_no_sign_in_and_opening_the_link_changes_nothing()
    {
        await OpenAsync();
        await AskAsync(_fan, "alerts");
        await AskAsync(_fan, "weekly");
        var key = await Fans.ScalarAsync("select email_key from fans.email_pref");
        var anon = _factory.Browser();
        const string state = "select alerts || '|' || weekly from fans.email_pref";

        Assert.Contains("Stop the weekly email", await anon.GetStringAsync($"/en/email/stop/{key}/weekly"));
        Assert.Equal("true|true", await Fans.ScalarAsync(state));

        // What Gmail's own Unsubscribe button sends.
        var r = await anon.PostAsync($"/en/email/stop/{key}/weekly", new FormUrlEncodedContent(new Dictionary<string, string> { ["List-Unsubscribe"] = "One-Click" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("true|false", await Fans.ScalarAsync(state));
        r = await anon.PostAsync($"/en/email/stop/{key}/weekly", new FormUrlEncodedContent(new Dictionary<string, string> { ["all"] = "true" }));
        Assert.Equal("false|false", await Fans.ScalarAsync(state));
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from fans.email_consent where not agreed and source = 'unsubscribe-link'"));

        Assert.Contains("doesn’t match any account", await anon.GetStringAsync($"/en/email/stop/{Guid.NewGuid()}/alerts"));
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/en/email/stop/{key}/everything")).StatusCode);
    }

    [DbFact]
    public async Task A_refused_email_is_tried_again_and_the_daily_limit_holds()
    {
        await OpenAsync(cap: 1);
        await FollowAsync(_fan);
        await AskAsync(_fan, "alerts");
        var other = await Fans.SignUpAsync(_factory, "other@example.com", "Other Fan");
        await FollowAsync(other);
        await AskAsync(other, "alerts");
        await PublishAsync(1800, "Kanaval opens");
        await RunAtAsync(21, 14);
        _factory.Email.Sent.Clear();

        _factory.Email.Refuse = true;
        Assert.Equal(0, await RunAtAsync(22, 15));
        Assert.Contains("Resend 403", (string)(await Fans.ScalarAsync("select last_error from fans.email_setting"))!);
        _factory.Email.Refuse = false;
        Assert.Equal(1, await RunAtAsync(22, 15, 15));
        Assert.Equal(0, await RunAtAsync(22, 15, 30)); // the limit for today
        Assert.Equal(1, await RunAtAsync(23, 15));     // the other fan still hears about it
        Assert.Equal(["fan@example.com", "other@example.com"], _factory.Email.Sent.Select(m => m.To).Order());
        Assert.Equal(DBNull.Value, await Fans.ScalarAsync("select last_error from fans.email_setting"));
    }

    [DbFact]
    public async Task Joining_offers_the_weekly_email_unticked_and_apart_from_the_terms()
    {
        await OpenAsync();
        var c = _factory.Browser();
        await c.SubmitFormAsync("/en/sign-in", new() { ["Email"] = "new@example.com" });
        await c.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("new@example.com") });
        var html = await c.GetStringAsync("/en/join");
        Assert.Contains("name=\"Weekly\" value=\"true\" />", html);
        await c.SubmitFormAsync("/en/join", new() { ["DisplayName"] = "New Fan", ["PreferredLang"] = "en", ["AcceptTerms"] = "true", ["Weekly"] = "true" });
        Assert.Equal("weekly|/en/join", await Fans.ScalarAsync("select list || '|' || source from fans.email_consent"));
        Assert.DoesNotContain("name=\"Weekly\"", await c.GetStringAsync("/en/join"));
    }
}
