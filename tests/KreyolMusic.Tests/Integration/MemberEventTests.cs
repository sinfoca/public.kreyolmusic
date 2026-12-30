using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class MemberEventTests : IAsyncLifetime
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _fan = null!;
    private HttpClient _other = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _fan = await Fans.SignUpAsync(_factory, "promoter@example.com", "Lakou Promo");
        _other = await Fans.SignUpAsync(_factory, "other@example.com", "Someone Else");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static Dictionary<string, string> Form(string title = "Rara in the Park", string start = "2027-03-20",
        string end = "", string url = "https://tickets.example.com/rara") => new()
    {
        ["Kind"] = "event", ["Title"] = title, ["SiteId"] = "1", ["Start"] = start, ["End"] = end,
        ["Summary"] = "An afternoon of rara bands.", ["Body"] = "Parc Jarry, 2 pm.\nFree.", ["ActionUrl"] = url,
        ["ActionText"] = "RSVP", ["CountryCode"] = "CA", ["City"] = "Montréal", ["Venue"] = "Parc Jarry",
    };

    private static async Task<object?> Q(string sql) => await Fans.ScalarAsync(sql);

    [DbFact]
    public async Task A_member_submits_an_event_that_waits_for_review_then_goes_live()
    {
        Assert.Contains("href=\"/en/account/events\"", await _fan.GetStringAsync("/en/account"));
        Assert.Contains("href=\"/en/account/events/edit\"", await _fan.GetStringAsync("/en/events"));

        var r = await _fan.SubmitMultipartAsync("/en/account/events/edit", Form(), ("Image", "poster.png", Png));
        Assert.Equal("/en/account/events", r.Location());
        var mine = await _fan.GetStringAsync("/en/account/events");
        Assert.Contains("Your event was sent for review", mine);
        Assert.Contains("Rara in the Park", mine);
        Assert.Contains("Awaiting review", mine);

        var id = (long)(await Q("select event_id from fans.member_event"))!;
        Assert.Equal("ac|pending|event|1|https://tickets.example.com/rara|image", await Q(
            $"select concat_ws('|', event_status, review_status, object_category, site_id, event_action_url, event_media) from public.tevent where event_id = {id}"));
        Assert.Contains("kreyolmusic/events/", (string)(await Q($"select event_media_content from public.tevent where event_id = {id}"))!);
        Assert.Equal("en|Rara in the Park|An afternoon of rara bands.|RSVP|t", await Q(
            $"select concat_ws('|', el_lang, el_title, el_short_description, el_action_text, is_original_version) from public.tevent_localized where event_id = {id}"));

        // Not on the public site until an admin publishes it.
        Assert.Equal(HttpStatusCode.NotFound, (await _factory.Browser().GetAsync($"/en/events/{id}/rara-in-the-park")).StatusCode);
        // The admin queue shows who submitted it.
        Assert.Equal("Lakou Promo (member)", await Q(
            $"select author_name from fans.fn_public_admin_event_list('pending', null, null, null, null, null, 50, 0) where event_id = {id}"));

        await Fans.ExecAsync($"update public.tevent set review_status = 'published' where event_id = {id}");
        mine = await _fan.GetStringAsync("/en/account/events");
        Assert.Contains("Published", mine);
        Assert.Contains($"href=\"/en/events/{id}/rara-in-the-park\"", mine);
        Assert.Equal(HttpStatusCode.OK, (await _factory.Browser().GetAsync($"/en/events/{id}/rara-in-the-park")).StatusCode);

        // A change sends it back to review and replaces the text.
        var edit = await _fan.GetStringAsync($"/en/account/events/edit/{id}");
        Assert.Contains("This event is published", edit);
        Assert.Contains("value=\"Rara in the Park\"", edit);
        r = await _fan.SubmitMultipartAsync($"/en/account/events/edit/{id}", Form(title: "Rara in the Park 2027"));
        Assert.Equal("/en/account/events", r.Location());
        Assert.Equal("pending|Rara in the Park 2027", await Q(
            $"select e.review_status || '|' || l.el_title from public.tevent e join public.tevent_localized l using (event_id) where event_id = {id}"));
        Assert.Contains("kreyolmusic/events/", (string)(await Q($"select event_media_content from public.tevent where event_id = {id}"))!);

        // Withdrawn: gone from the list and the site.
        r = await _fan.SubmitFormAsync("/en/account/events", new(), $"/en/account/events?handler=withdraw&id={id}");
        Assert.Equal("/en/account/events", r.Location());
        mine = await _fan.GetStringAsync("/en/account/events");
        Assert.Contains("The event was withdrawn", mine);
        Assert.DoesNotContain("Rara in the Park", mine);
        Assert.Equal("deleted", await Q($"select review_status from public.tevent where event_id = {id}"));
    }

    [DbFact]
    public async Task Only_the_member_who_submitted_an_event_can_change_it()
    {
        await _fan.SubmitMultipartAsync("/en/account/events/edit", Form());
        var id = (long)(await Q("select event_id from fans.member_event"))!;
        Assert.Equal(HttpStatusCode.NotFound, (await _other.GetAsync($"/en/account/events/edit/{id}")).StatusCode);
        Assert.DoesNotContain("Rara in the Park", await _other.GetStringAsync("/en/account/events"));
        await _other.SubmitFormAsync("/en/account/events/edit", new(), $"/en/account/events?handler=withdraw&id={id}");
        Assert.Equal("pending", await Q($"select review_status from public.tevent where event_id = {id}"));
        // An admin's own event can't be taken over either.
        Assert.Equal(HttpStatusCode.NotFound, (await _fan.GetAsync("/en/account/events/edit/70")).StatusCode);

        var anon = _factory.Browser();
        var r = await anon.GetAsync("/en/account/events");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("/en/sign-in", r.Location());
    }

    [DbFact]
    public async Task Bad_events_are_refused_with_a_reason()
    {
        async Task<string> Try(Dictionary<string, string> f) =>
            await (await _fan.SubmitMultipartAsync("/en/account/events/edit", f)).Content.ReadAsStringAsync();

        Assert.Contains("Choose a date from today up to two years ahead", await Try(Form(start: "2026-12-01")));
        Assert.Contains("Choose a date from today up to two years ahead", await Try(Form(start: "2030-01-01")));
        Assert.Contains("The end date must be after the start", await Try(Form(end: "2027-03-01")));
        foreach (var missing in new[] { "City", "CountryCode" })
        {
            var f = Form();
            f[missing] = missing == "City" ? " " : "XX";
            Assert.Contains("Choose the country and the city", await Try(f));
        }
        Assert.Contains("Check the link", await Try(Form(url: "javascript:alert(1)")));
        Assert.Contains("Add the event", await Try(Form(title: " ")));
        Assert.Contains("The image must be a JPEG", await (await _fan.SubmitMultipartAsync("/en/account/events/edit", Form(),
            ("Image", "x.png", "not an image"u8.ToArray()))).Content.ReadAsStringAsync());
        Assert.Equal(0L, await Q("select count(*) from fans.member_event"));

        for (var i = 0; i < 10; i++)
            Assert.Equal("/en/account/events", (await _fan.SubmitMultipartAsync("/en/account/events/edit", Form($"Show {i}"))).Location());
        Assert.Contains("You have 10 events awaiting review", await Try(Form("One too many")));
    }
}
