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
        var r = await c.AdminSignInAsync(_factory, new() { ["email"] = email, ["password"] = password });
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
        Assert.Contains("<h3>Events to review</h3>", await _owner.GetStringAsync("/admin/figures"));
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
    public async Task The_hero_dates_can_be_a_range()
    {
        const string saved = "select concat_ws('|', hero_date, hero_date_end) from public.tevent where event_id = 70";
        var form = Form("keep");
        (form["HeroDate"], form["HeroEnd"]) = ("2027-02-10", "2027-02-15");
        Assert.Equal("/admin/events/70", (await _owner.SubmitMultipartAsync("/admin/events/70", form, [])).Location());
        Assert.Equal("2027-02-10|2027-02-15", await Q(saved));
        Assert.Contains("name=\"HeroEnd\" value=\"2027-02-15\"", await _owner.GetStringAsync("/admin/events/70"));

        form["HeroEnd"] = "2027-02-09";
        Assert.Contains("id=\"hero-end-error\">The hero end date (9 Feb 2027) is before", await (await _owner.SubmitMultipartAsync("/admin/events/70", form, [])).Content.ReadAsStringAsync());
        (form["HeroDate"], form["HeroEnd"]) = ("", "2027-02-15");
        Assert.Contains("Add the hero start date", await (await _owner.SubmitMultipartAsync("/admin/events/70", form, [])).Content.ReadAsStringAsync());
        Assert.Equal("2027-02-10|2027-02-15", await Q(saved));

        // Empty means one day.
        (form["HeroDate"], form["HeroEnd"]) = ("2027-02-10", "");
        await _owner.SubmitMultipartAsync("/admin/events/70", form, []);
        Assert.Equal("2027-02-10", await Q(saved));
    }

    [DbFact]
    public async Task The_place_is_optional_but_never_half_filled()
    {
        const string place = "select concat_ws('|', is_online, venue, city, country_code) from fans.event_place where event_id = 70";
        var form = Form("keep");
        form["City"] = "Montréal";
        Assert.Contains("Choose the country and the city", await (await _owner.SubmitMultipartAsync("/admin/events/70", form)).Content.ReadAsStringAsync());
        Assert.Null(await Q(place));

        (form["CountryCode"], form["Venue"]) = ("CA", "Parc Jarry");
        Assert.Equal("/admin/events/70", (await _owner.SubmitMultipartAsync("/admin/events/70", form)).Location());
        Assert.Equal("f|Parc Jarry|Montréal|CA", await Q(place));
        Assert.Contains("value=\"Parc Jarry\"", await _owner.GetStringAsync("/admin/events/70"));

        await _owner.SubmitMultipartAsync("/admin/events/70", Form("keep"));
        Assert.Null(await Q(place));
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
        var refused = System.Net.WebUtility.HtmlDecode(await (await _owner.SubmitMultipartAsync("/admin/events/new", bad, [])).Content.ReadAsStringAsync());
        Assert.Contains("id=\"end-error\">The event's end date (1 Jan 2027) is before the event's start date (14 Feb 2027).", refused);
        // Its hero dates are fine, so nothing points at them.
        Assert.DoesNotContain("hero-end-error", refused);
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

    [DbFact]
    public async Task The_dashboard_flags_events_that_need_attention()
    {
        // Today is 2026-12-21: a past show still awaiting review, and hero dates before and after today.
        await Q("""
            insert into public.tevent (event_id, site_id, event_status, review_status, event_date_start, object_category)
            values (80, 5, 'ac', 'pending', '2026-12-01', 'event');
            insert into public.tevent_localized (event_id, el_lang, el_title, el_short_description, is_original_version)
            values (80, 'en', 'Old concert', 'Already happened', true);
            update public.tevent set hero_date = '2026-12-15' where event_id = 65;
            update public.tevent set hero_date = '2026-12-27' where event_id = 70;
            select 1
            """);
        var html = await _owner.GetStringAsync("/admin/figures");
        Assert.Contains("1 past event is still awaiting review.", html);
        Assert.Contains("1 historical event has its anniversary in the next 30 days but still awaits review.", html);
        Assert.DoesNotContain("No live events or anniversaries", html);
        Assert.Contains("<h3>Home page hero</h3>", html);
        Assert.Matches(@"href=""/admin/events/65"">Kilti Lakay Show</a> <span class=""meta"">since 15 Dec 2026", html);
        Assert.Matches(@"href=""/admin/events/70"">Kilti Lakay Show</a> <span class=""meta"">from 27 Dec 2026", html);
        Assert.Matches(@"flag=no_image"">No image</a><strong>6</strong>", html);
        Assert.Matches(@"flag=no_link"">No ticket or info link</a><strong>6</strong>", html);
        Assert.Contains("<h3>Coming up by culture</h3>", html);
        Assert.Matches(@"culture=1"">Haiti</a><strong>2</strong>", html);
        Assert.Contains("<strong>Nothing coming:</strong>", html);
        Assert.Contains("Dominica", html);
        Assert.Contains("<h3>Next 14 days</h3>", html);
        Assert.Matches(@"<li class=""empty today"">\s*<span class=""day"">Mon<strong>21</strong>", html);

        // Each figure opens the list filtered to its events.
        var stale = await _owner.GetStringAsync("/admin/events?flag=stale");
        Assert.Contains("Past events still awaiting review", stale);
        Assert.Contains("Old concert", stale);
        Assert.DoesNotContain("Creole Heritage Month", stale);
        Assert.Contains("Take all 1 offline", stale);
        var soon = await _owner.GetStringAsync("/admin/events?flag=anniversary");
        Assert.Contains("Creole Heritage Month", soon);
        Assert.DoesNotContain("Old concert", soon);
        var noImage = await _owner.GetStringAsync("/admin/events?flag=no_image");
        Assert.DoesNotContain("Émission", noImage);
        Assert.Contains("6 events", noImage);

        // Taking the past ones offline in one go leaves historical events alone, and is logged.
        var r = await _owner.SubmitFormAsync("/admin/events?flag=stale", new(), postUrl: "/admin/events?handler=offlinestale");
        Assert.Equal("/admin/events?state=offline", r.Location());
        Assert.Equal("unpublished_by_admin|unpublished_by_admin", await Q("select event_status || '|' || review_status from public.tevent where event_id = 80"));
        Assert.Equal("pending", await Q("select review_status from public.tevent where event_id = 3"));
        Assert.Equal("1 events", await Q("select detail from fans.admin_log where action = 'event.offline_stale'"));
        Assert.DoesNotContain("past event is still awaiting review", await _owner.GetStringAsync("/admin/figures"));
    }

    [DbFact]
    public async Task Only_event_admins_can_take_past_events_offline()
    {
        await Q("insert into public.tevent (event_id, site_id, event_status, review_status, event_date_start, object_category) values (80, 5, 'ac', 'pending', '2026-12-01', 'event'); select 1");
        Assert.Equal(-1, await Q("select fans.fn_public_admin_event_offline_stale('00000000-0000-0000-0000-000000000006', '2026-12-21')"));
        Assert.Equal("pending", await Q("select review_status from public.tevent where event_id = 80"));
    }
}
