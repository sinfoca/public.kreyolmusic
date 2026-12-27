using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class MarketTests : IAsyncLifetime
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly KreyolWebFactory _factory = new();
    private HttpClient _owner = null!;
    private HttpClient _other = null!;
    private HttpClient _admin = null!;
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _owner = await Fans.SignUpAsync(_factory, "shop@example.com", "Eritaj Nou");
        _other = await Fans.SignUpAsync(_factory, "other@example.com", "Someone Else");
        _admin = await Fans.SignUpAsync(_factory, "admin@example.com", "Admin Jeff");
        await Fans.SetRoleAsync("admin@example.com", "admin");
        _anon = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpResponseMessage> Open(string name, string url, int siteId = 0, byte[]? logo = null) =>
        _owner.SubmitMultipartAsync("/en/account/stores/edit", new()
        {
            ["Name"] = name, ["ShopUrl"] = url, ["SiteId"] = siteId.ToString(), ["Tagline"] = "Haitian art and heritage",
            ["CategoryId"] = "1", ["CountryCode"] = "HT", ["City"] = "Jacmel",
            ["Description"] = "Paintings.\nPrints and gifts.",
        }, logo is null ? null : ("Logo", "logo.png", logo));

    private Task<HttpResponseMessage> SetStatus(long id, string status) =>
        _admin.SubmitFormAsync("/en/account", new() { ["id"] = id.ToString(), ["status"] = status },
            "/en/moderation/stores?handler=set&tab=pending");

    private async Task<HttpClient> SignInAsync(string email)
    {
        var c = _factory.Browser();
        await c.SubmitFormAsync("/en/sign-in", new() { ["Email"] = email });
        var r = await c.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor(email) });
        Assert.Equal("/en/account", r.Location());
        return c;
    }

    private static async Task<string> Html(HttpClient c, string url) => await (await c.GetAsync(url)).Content.ReadAsStringAsync();

    [DbFact]
    public async Task A_new_store_waits_for_approval_then_is_listed_for_six_free_months()
    {
        var r = await Open("Eritaj Nou Art", "eritajnou.example.com/shop", 1, Png);
        Assert.Equal("/en/account/stores", r.Location());
        Assert.Contains("Your 6 free months start then", await Html(_owner, "/en/account/stores"));
        Assert.Equal("https://eritajnou.example.com/shop", await Fans.ScalarAsync("select shop_url from fans.store"));

        // Waiting: the owner sees it with a note, the public doesn't.
        Assert.Contains("Waiting for approval", await Html(_owner, "/en/account/stores"));
        Assert.Contains("waiting for approval", await Html(_owner, "/en/marketplace/1/eritaj-nou-art"));
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/1/eritaj-nou-art")).StatusCode);
        Assert.DoesNotContain("Eritaj Nou Art", await Html(_anon, "/en/marketplace"));
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/1/visit")).StatusCode);

        // The admin sees it with the owner's email and approves it.
        var queue = await Html(_admin, "/en/moderation/stores");
        Assert.Contains("Eritaj Nou Art", queue);
        Assert.Contains("shop@example.com", queue);
        Assert.Equal("/en/moderation/stores?status=pending", (await SetStatus(1, "active")).Location());
        Assert.Equal(new DateTime(2027, 6, 21, 12, 0, 0, DateTimeKind.Utc),
            ((DateTime)(await Fans.ScalarAsync("select trial_ends_at at time zone 'utc' from fans.store"))!));

        // Listed: marketplace, its culture's list, its own page, the home page banner.
        Assert.Contains("Eritaj Nou Art", await Html(_anon, "/en/marketplace"));
        var haiti = await Html(_anon, "/1/en/businesses");
        Assert.Contains("Eritaj Nou Art", haiti);
        Assert.Contains("href=\"/1/en/businesses/1/eritaj-nou-art\"", haiti); // stays inside the culture
        Assert.Contains("class=\"culture-nav\"", haiti);
        Assert.Contains("href=\"/1/en/businesses\" aria-current=\"page\"", haiti);
        Assert.Contains("action=\"/1/en/businesses\"", haiti);
        Assert.DoesNotContain("Eritaj Nou Art", await Html(_anon, "/5/en/businesses"));
        var inCulture = await Html(_anon, "/1/en/businesses/1/eritaj-nou-art");
        Assert.Contains("class=\"culture-nav\"", inCulture);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162/en/marketplace/1/eritaj-nou-art\"", inCulture);
        Assert.Equal("/1/en/businesses/1/eritaj-nou-art", (await _anon.GetAsync("/1/en/businesses/1/old-name")).Location());
        Assert.Equal("/en/marketplace/1/eritaj-nou-art", (await _anon.GetAsync("/5/en/businesses/1/eritaj-nou-art")).Location());
        // The older ?culture= address moves into the culture.
        var old = await _anon.GetAsync("/en/marketplace?culture=1&q=prints");
        Assert.Equal(HttpStatusCode.MovedPermanently, old.StatusCode);
        Assert.Equal("/1/en/businesses?q=prints", old.Location());
        Assert.Contains("href=\"/1/en/businesses\"", await Html(_anon, "/1/en"));
        var page = await Html(_anon, "/fr/marketplace/1/eritaj-nou-art");
        Assert.Contains("Visiter le site", page);
        Assert.Contains("<p>Prints and gifts.</p>", page);
        Assert.Contains("Partner business", await Html(_anon, "/en"));

        // "Visit store" counts the visit and sends the shopper to the shop.
        var visit = await _anon.GetAsync("/en/marketplace/1/visit");
        Assert.Equal(HttpStatusCode.Redirect, visit.StatusCode);
        Assert.Equal("https://eritajnou.example.com/shop", visit.Location());
        Assert.Contains("1 visits sent", await Html(_owner, "/en/account/stores"));

        // The logo is served from the site, as an image.
        var logo = await _anon.GetAsync("/market/logo/1");
        Assert.Equal("image/png", logo.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await logo.Content.ReadAsByteArrayAsync());

        // Six months later the store is hidden, not deleted, and its owner is told why.
        _factory.Time.Advance(TimeSpan.FromDays(183));
        Assert.DoesNotContain("Eritaj Nou Art", await Html(_anon, "/en/marketplace"));
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/1/visit")).StatusCode);
        var owner = await SignInAsync("shop@example.com"); // the old sign-in has expired by now
        Assert.Contains("Hidden (time is over)", await Html(owner, "/en/account/stores"));

        // Paying extends it (the payment step comes later; here the date is set directly).
        await Fans.ExecAsync("update fans.store set paid_until = '2027-08-01'");
        Assert.Contains("Eritaj Nou Art", await Html(_anon, "/en/marketplace"));
    }

    [DbFact]
    public async Task A_store_for_all_cultures_shows_in_every_culture()
    {
        await Open("Kreyol Wear", "https://wear.example.com");
        await SetStatus(1, "active");
        Assert.Contains("Kreyol Wear", await Html(_anon, "/5/en/businesses"));
        Assert.Contains("href=\"/5/en/businesses/1/kreyol-wear\"", await Html(_anon, "/5/en/businesses"));
        Assert.Equal(HttpStatusCode.OK, (await _anon.GetAsync("/5/en/businesses/1/kreyol-wear")).StatusCode);
        Assert.Contains("All cultures", await Html(_anon, "/en/marketplace"));
    }

    [DbFact]
    public async Task Bad_links_and_files_are_refused()
    {
        Assert.Contains("starting with https://", await (await Open("Shop", "http://insecure.example.com")).Content.ReadAsStringAsync());
        Assert.Contains("starting with https://", await (await Open("Shop", "javascript:alert(1)")).Content.ReadAsStringAsync());
        Assert.Contains("PNG, JPEG or WebP image",
            await (await Open("Shop", "https://ok.example.com", logo: "<svg onload=x>"u8.ToArray())).Content.ReadAsStringAsync());
        Assert.Contains("name of 2 to 80", await (await Open("x", "https://ok.example.com")).Content.ReadAsStringAsync());
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.store"));
    }

    [DbFact]
    public async Task Only_the_owner_edits_and_only_admins_approve()
    {
        await Open("Mine", "https://mine.example.com");
        Assert.Equal(HttpStatusCode.NotFound, (await _other.GetAsync("/en/account/stores/edit/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _owner.GetAsync("/en/moderation/stores")).StatusCode);

        var r = await _owner.SubmitMultipartAsync("/en/account/stores/edit/1", new()
            { ["Name"] = "Mine Renamed", ["ShopUrl"] = "https://mine.example.com", ["SiteId"] = "0", ["CategoryId"] = "1", ["CountryCode"] = "HT" });
        Assert.Equal("/en/account/stores", r.Location());
        Assert.Equal("Mine Renamed", await Fans.ScalarAsync("select name from fans.store"));
        Assert.Equal("pending", await Fans.ScalarAsync("select status from fans.store"));

        await SetStatus(1, "active");
        await SetStatus(1, "suspended");
        Assert.DoesNotContain("Mine Renamed", await Html(_anon, "/en/marketplace"));
        Assert.Equal("store.suspended", await Fans.ScalarAsync("select event from fans.audit_log order by log_id desc limit 1"));
    }

    [DbFact]
    public async Task A_new_member_who_signs_in_to_open_a_store_lands_on_the_store_form()
    {
        var c = _factory.Browser();
        var r = await c.GetAsync("/en/account/stores/edit");
        Assert.Equal("/en/sign-in?returnUrl=%2Fen%2Faccount%2Fstores%2Fedit", r.Location());
        await c.SubmitFormAsync(r.Location(), new() { ["Email"] = "newshop@example.com", ["ReturnUrl"] = "/en/account/stores/edit" });
        r = await c.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("newshop@example.com") });
        Assert.Equal("/en/join", r.Location());
        r = await c.SubmitFormAsync("/en/join", new()
            { ["DisplayName"] = "New Shop", ["PreferredLang"] = "en", ["SiteId"] = "", ["AcceptTerms"] = "true" });
        Assert.Equal("/en/account/stores/edit", r.Location());
        Assert.Contains("Send for approval", await Html(c, "/en/account/stores/edit"));
    }
}
