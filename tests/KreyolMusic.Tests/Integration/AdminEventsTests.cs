using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminEventsTests : IAsyncLifetime
{
    private const string OwnerId = "00000000-0000-0000-0000-000000000001";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _owner = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _owner = await SignInAsync("owner@example.com", "owner-pass-1");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var c = _factory.Browser();
        var r = await c.SubmitFormAsync("/admin/sign-in", new() { ["email"] = email, ["password"] = password });
        Assert.Equal("/admin", r.Location());
        return c;
    }

    private static Dictionary<string, string> Form(string intent, string title = "Kompa Fest Montréal", string kind = "event") => new()
    {
        ["EventTitle"] = title, ["Language"] = "en", ["SiteId"] = "1", ["Kind"] = kind, ["Start"] = "2027-02-14",
        ["End"] = "2027-02-15", ["HeroDate"] = "2027-02-10", ["Summary"] = "Two nights of kompa.",
        ["Body"] = "<p>With <strong>T-Vice</strong>.</p><script>alert(1)</script>", ["ActionText"] = "Get tickets",
        ["ActionUrl"] = "https://tickets.example.com/kompa", ["InstagramUrl"] = "https://instagram.com/kompafest", ["intent"] = intent,
    };

    private static async Task<object?> Q(string sql) => await Fans.ScalarAsync(sql);

    [DbFact]
    public async Task The_list_shows_events_with_counts_and_filters()
    {
        var html = await _owner.GetStringAsync("/admin/events");
        Assert.Contains("Kilti Lakay Show", html);
        Assert.Contains("href=\"/admin/events/70\"", html);
        Assert.Contains("Podcast / show: Kilti Lakay", html);
        Assert.Matches(@"Live <span>\d+</span>", html);
        var shows = await _owner.GetStringAsync("/admin/events?kind=historical");
        Assert.DoesNotContain("Kilti Lakay Show", shows);
        Assert.Contains("href=\"/admin/events\"", await _owner.GetStringAsync("/admin"));
        Assert.Contains("<h2>Events to review</h2>", await _owner.GetStringAsync("/admin"));
    }

    [DbFact]
    public async Task Publishing_a_new_event_writes_it_like_the_current_admin()
    {
        Assert.Contains("name=\"EventTitle\"", await _owner.GetStringAsync("/admin/events/new"));
        var r = await _owner.SubmitMultipartAsync("/admin/events/new", Form("publish"), [("Image", "poster.png", Png)]);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var id = long.Parse(r.Location().Split('/').Last());
        Assert.Equal("1|ac|published|event|2027-02-14 00:00:00|2027-02-15 00:00:00|14|2|2027-02-10|image|" +
                     "https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/events/test-1.png|" +
                     "https://tickets.example.com/kompa|https://instagram.com/kompafest|" + OwnerId,
            await Q($"select concat_ws('|', site_id, event_status, review_status, object_category, event_date_start, event_date_end, event_date_day, event_date_month, hero_date, event_media, event_media_content, event_action_url, event_instagram_url, author_id) from public.tevent where event_id = {id}"));
        Assert.Equal("1|en|Kompa Fest Montréal|Two nights of kompa.|Get tickets|t",
            await Q($"select concat_ws('|', site_id, el_lang, el_title, el_short_description, el_action_text, is_original_version) from public.tevent_localized where event_id = {id}"));
        var body = (string)(await Q($"select el_description from public.tevent_localized where event_id = {id}"))!;
        Assert.Contains("<strong>T-Vice</strong>", body);
        Assert.DoesNotContain("script", body);
        Assert.Equal("event.create", await Q("select action from fans.admin_log where action like 'event.%'"));
        Assert.Contains("Published.", await _owner.GetStringAsync($"/admin/events/{id}"));
        Assert.Equal(HttpStatusCode.OK, (await _factory.Browser().GetAsync($"/en/events/{id}/kompa-fest-montreal")).StatusCode);
    }

    [DbFact]
    public async Task Translations_review_and_offline()
    {
        var fr = Form("keep", "Saison Makaya", "cultural");
        fr["Language"] = "fr";
        await _owner.SubmitMultipartAsync("/admin/events/69?lang=fr", fr, []);
        Assert.Equal("Saison Makaya", await Q("select el_title from public.tevent_localized where event_id = 69 and el_lang = 'fr'"));
        Assert.Equal("false", await Q("select is_original_version::text from public.tevent_localized where event_id = 69 and el_lang = 'fr'"));

        await _owner.SubmitMultipartAsync("/admin/events/69", Form("offline", "Makaya season", "cultural"), []);
        Assert.Equal("unpublished_by_admin|unpublished_by_admin", await Q("select concat_ws('|', event_status, review_status) from public.tevent where event_id = 69"));
        Assert.Contains("state-offline", await _owner.GetStringAsync("/admin/events?state=offline"));

        await _owner.SubmitMultipartAsync("/admin/events/69", Form("review", "Makaya season", "cultural"), []);
        Assert.Equal("pending", await Q("select review_status from public.tevent where event_id = 69"));
    }

    [DbFact]
    public async Task Problems_are_explained_and_only_event_admins_can_save()
    {
        var before = await Q("select count(*) from public.tevent");
        var bad = Form("publish");
        bad["End"] = "2027-01-01";
        Assert.Contains("end date is before", await (await _owner.SubmitMultipartAsync("/admin/events/new", bad, [])).Content.ReadAsStringAsync());
        var show = Form("publish", kind: "show");
        Assert.Contains("Choose the show", await (await _owner.SubmitMultipartAsync("/admin/events/new", show, [])).Content.ReadAsStringAsync());
        var link = Form("publish");
        link["ActionUrl"] = "javascript:alert(1)";
        Assert.Contains("must start with https://", await (await _owner.SubmitMultipartAsync("/admin/events/new", link, [])).Content.ReadAsStringAsync());
        Assert.Equal(before, await Q("select count(*) from public.tevent"));

        show["ShowId"] = "1";
        var ok = await _owner.SubmitMultipartAsync("/admin/events/new", show, []);
        var id = long.Parse(ok.Location().Split('/').Last());
        Assert.Equal("show|1", await Q($"select concat_ws('|', object_category, object_category_id) from public.tevent where event_id = {id}"));

        // The editor manages News and Community only.
        var editor = await SignInAsync("editor@example.com", "editor-pass-1");
        Assert.Equal("/admin", (await editor.GetAsync("/admin/events")).Location());
        Assert.Equal("not_allowed", await Q(
            "select outcome from fans.fn_public_admin_event_save('00000000-0000-0000-0000-000000000006', null, 1, 'event', null, '2027-01-01', null, null, 'en', 't', 's', null, null, null, null, null, null, null, false, null, 'publish', false, now())"));
    }
}
