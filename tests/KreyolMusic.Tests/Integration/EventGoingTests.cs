using System.Net;
using KreyolMusic.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace KreyolMusic.Tests.Integration;

/// <summary>An event's place, "I'm going", and the reminder the day before. The test clock starts at 7 am
/// Eastern on 21 December 2026; event 70 is on 28 December.</summary>
public sealed class EventGoingTests : IAsyncLifetime
{
    private const string Kilti = "/en/events/70/kilti-lakay-show";
    private const string Going = "/en/events/70/going";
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

    private static Task PlaceAsync(long id = 70) => Fans.ExecAsync(
        $"insert into fans.event_place (event_id, venue, address, city, country_code) values ({id}, 'Parc Jarry', '285 rue Gary-Carter', 'Montréal', 'CA')");

    private Task<HttpResponseMessage> AnswerAsync(HttpClient fan, bool going, bool remind = false) =>
        fan.SubmitFormAsync(Kilti, new() { ["isGoing"] = going ? "true" : "false", ["remind"] = remind ? "true" : "false" }, Going);

    private async Task<int> SendAtAsync(DateTimeOffset now)
    {
        _factory.Time.SetUtcNow(now);
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EventReminders>().SendDueAsync();
    }

    [DbFact]
    public async Task The_place_shows_on_the_event_in_lists_and_to_google()
    {
        var before = await _fan.GetStringAsync(Kilti);
        Assert.DoesNotContain("event-where", before);
        Assert.DoesNotContain("\"@type\":\"Event\"", before); // Google needs a location

        await PlaceAsync();
        var html = await _fan.GetStringAsync(Kilti);
        Assert.Contains("<strong>Parc Jarry</strong>", html);
        Assert.Contains("285 rue Gary-Carter, Montréal, Canada", html);
        Assert.Contains("https://www.google.com/maps/search/?api=1&amp;query=Parc%20Jarry", html);
        Assert.Contains("\"@type\":\"Event\"", html);
        Assert.Contains("\"startDate\":\"2026-12-28\"", html);
        Assert.Contains("\"streetAddress\":\"285 rue Gary-Carter\"", html);
        Assert.Contains("\"addressCountry\":\"CA\"", html);
        Assert.Contains("https://wa.me/?text=Kilti%20Lakay%20Show%20http%3A%2F%2Flocalhost%2Fen%2Fevents%2F", html);
        Assert.Contains("og:url\" content=\"http://localhost/en/events/", html);
        Assert.Contains("Montréal, Canada", await _fan.GetStringAsync("/en/events"));

        await Fans.ExecAsync("delete from fans.event_place; insert into fans.event_place (event_id, is_online) values (70, true)");
        html = await _fan.GetStringAsync(Kilti);
        Assert.Contains("Online event", html);
        Assert.DoesNotContain("\"@type\":\"Event\"", html);
    }

    [DbFact]
    public async Task A_member_gives_the_place_and_can_change_it()
    {
        await Fans.ExecAsync("update fans.member set country_code = 'US', city = 'Miami'");
        var page = await _fan.GetStringAsync("/en/account/events/edit");
        Assert.Contains("name=\"City\" type=\"text\" maxlength=\"80\" value=\"Miami\"", page); // the fan's own town to start with

        Dictionary<string, string> form = new()
        {
            ["Kind"] = "event", ["Title"] = "Konpa Night", ["SiteId"] = "1", ["Start"] = "2027-03-20", ["Summary"] = "Live bands.",
            ["CountryCode"] = "US", ["City"] = "Miami", ["Venue"] = "Little Haiti Cultural Center", ["Address"] = "212 NE 59th Terrace",
        };
        Assert.Equal("/en/account/events", (await _fan.SubmitMultipartAsync("/en/account/events/edit", form)).Location());
        var id = (long)(await Fans.ScalarAsync("select event_id from fans.member_event"))!;
        const string place = "select concat_ws('|', is_online, venue, address, city, country_code) from fans.event_place";
        Assert.Equal("f|Little Haiti Cultural Center|212 NE 59th Terrace|Miami|US", await Fans.ScalarAsync(place));
        Assert.Contains("value=\"Little Haiti Cultural Center\"", await _fan.GetStringAsync($"/en/account/events/edit/{id}"));

        // Online: the place fields no longer count.
        form["IsOnline"] = "true";
        await _fan.SubmitMultipartAsync($"/en/account/events/edit/{id}", form);
        Assert.Equal("t", await Fans.ScalarAsync(place));

        // Someone else can't change it.
        var other = await Fans.SignUpAsync(_factory, "other@example.com", "Someone Else");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/en/account/events/edit/{id}")).StatusCode);
        Assert.Equal("not_found", await Fans.ScalarAsync(
            $"select outcome from fans.fn_public_member_event_place_save((select member_id from fans.member where email = 'other@example.com'), {id}, 1, 'event', '2027-03-20', null, 'en', 'x', 'x', null, null, null, false, null, false, 'Mine now', null, 'Miami', 'US', '2026-12-21')"));
        Assert.Equal("t", await Fans.ScalarAsync(place));
    }

    [DbFact]
    public async Task Fans_say_they_are_going_and_can_change_their_mind()
    {
        var anon = _factory.Browser();
        var html = await anon.GetStringAsync(Kilti);
        Assert.Contains("I’m going", html);
        Assert.DoesNotContain("going</span>", html); // no count while nobody is
        var r = await AnswerAsync(anon, true);
        Assert.StartsWith("/en/sign-in", r.Location());
        Assert.Equal(Kilti + "#going", (await _fan.GetAsync(Going)).Location()); // where sign-in sends them back

        Assert.Equal(Kilti + "#going", (await AnswerAsync(_fan, true, remind: true)).Location());
        html = await _fan.GetStringAsync(Kilti);
        Assert.Contains("You’re going", html);
        Assert.Contains("1 fan is going", html);
        Assert.Contains("We’ll email you the day before.", html);
        Assert.Contains($"href=\"{Kilti}\"", await _fan.GetStringAsync("/en/account"));
        Assert.Contains("\"events_going\"", await _fan.GetStringAsync("/en/account/data"));

        await AnswerAsync(_fan, true, remind: false);
        Assert.Contains("No email reminder.", await _fan.GetStringAsync(Kilti));
        Assert.Contains("1 fan is going", await anon.GetStringAsync(Kilti));

        await AnswerAsync(_fan, false);
        Assert.DoesNotContain("1 fan is going", await _fan.GetStringAsync(Kilti));
        Assert.Contains("None yet.", await _fan.GetStringAsync("/en/account"));
    }

    [DbFact]
    public async Task Nobody_can_go_to_a_past_historical_or_unpublished_event()
    {
        foreach (var path in new[] { "/en/events/65/kilti-lakay-show", "/en/events/57/battle-of-vertieres" })
            Assert.DoesNotContain("I’m going", await _fan.GetStringAsync(path));
        foreach (var id in new[] { 65, 57 })
            await _fan.SubmitFormAsync(Kilti, new() { ["isGoing"] = "true" }, $"/en/events/{id}/going");
        var r = await _fan.SubmitFormAsync(Kilti, new() { ["isGoing"] = "true" }, "/en/events/3/going");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.event_going"));
    }

    [DbFact]
    public async Task The_reminder_goes_out_once_the_day_before_to_those_who_asked()
    {
        await PlaceAsync();
        await AnswerAsync(_fan, true, remind: true);
        var quiet = await Fans.SignUpAsync(_factory, "quiet@example.com", "No Mail");
        await AnswerAsync(quiet, true);
        var french = await Fans.SignUpAsync(_factory, "paris@example.com", "Paris Fan");
        await Fans.ExecAsync("update fans.member set lang = 'fr', time_zone = 'Europe/Paris' where email = 'paris@example.com'");
        await AnswerAsync(french, true, remind: true);
        _factory.Email.Sent.Clear();

        Assert.Equal(0, await SendAtAsync(new(2026, 12, 26, 18, 0, 0, TimeSpan.Zero))); // two days before
        Assert.Equal(1, await SendAtAsync(new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero))); // 10 am in Paris, 4 am in Eastern time
        var fr = Assert.Single(_factory.Email.Sent);
        Assert.Equal("paris@example.com", fr.To);
        Assert.Equal("Demain : Émission Kilti Lakay", fr.Subject);
        Assert.Contains("28 décembre 2026", fr.Text);
        Assert.Contains("/fr/events/70/emission-kilti-lakay", fr.Text);

        // A refused email is tried again; a sent one never is.
        _factory.Email.Refuse = true;
        Assert.Equal(0, await SendAtAsync(new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero)));
        _factory.Email.Refuse = false;
        Assert.Equal(1, await SendAtAsync(new(2026, 12, 27, 15, 15, 0, TimeSpan.Zero)));
        Assert.Equal(0, await SendAtAsync(new(2026, 12, 27, 15, 30, 0, TimeSpan.Zero)));
        var en = _factory.Email.Sent[^1];
        Assert.Equal(("fan@example.com", "Tomorrow: Kilti Lakay Show"), (en.To, en.Subject));
        Assert.Contains("Parc Jarry, 285 rue Gary-Carter, Montréal, Canada", en.Text);
        Assert.DoesNotContain(_factory.Email.Sent, m => m.To == "quiet@example.com");

        // A new date gets a new reminder, but not while the event is off the site.
        await Fans.ExecAsync("update public.tevent set event_date_start = '2026-12-30', review_status = 'pending' where event_id = 70");
        Assert.Equal(0, await SendAtAsync(new(2026, 12, 29, 15, 0, 0, TimeSpan.Zero)));
        await Fans.ExecAsync("update public.tevent set review_status = 'published' where event_id = 70");
        Assert.Equal(2, await SendAtAsync(new(2026, 12, 29, 15, 15, 0, TimeSpan.Zero)));
    }
}
