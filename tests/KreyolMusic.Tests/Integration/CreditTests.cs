using System.Net;
using System.Text;
using KreyolMusic.Core.Credits;
using KreyolMusic.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace KreyolMusic.Tests.Integration;

/// <summary>Credits: welcome credits, what a listing costs and shows, promotions, packs and the admin page.
/// The test clock starts on Monday 21 December 2026, noon UTC.</summary>
public sealed class CreditTests : IAsyncLifetime
{
    private const string Credits = "/en/account/credits";
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _owner = null!;
    private HttpClient _admin = null!;
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _owner = await Fans.SignUpAsync(_factory, "owner@example.com", "Owner");
        _admin = await Fans.SignUpAsync(_factory, "admin@example.com", "Admin");
        await Fans.SetRoleAsync("admin@example.com", "admin");
        _anon = _factory.Browser();
        _factory.Email.Sent.Clear();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task SwitchAsync(bool on = true) => Assert.Equal(true, await Fans.ScalarAsync(
        "select fans.fn_public_credit_admin_switch('00000000-0000-0000-0000-000000000001', @on, @now)", ("on", on), ("now", _factory.Time.GetUtcNow())));

    private static async Task<int> BalanceAsync(string email = "owner@example.com") =>
        await Fans.ScalarAsync("select a.balance from fans.credit_account a join fans.member m using (member_id) where m.email = @e", ("e", email)) as int? ?? 0;

    private async Task GiveAsync(int credits) => Assert.Equal("ok", await Fans.ScalarAsync(
        "select fans.fn_public_credit_admin_adjust('00000000-0000-0000-0000-000000000001', 'owner@example.com', @n, 'Test', @now)",
        ("n", credits), ("now", _factory.Time.GetUtcNow())));

    private static Dictionary<string, string> Shop(string name = "Soley Wear", string ways = "online") => new()
    {
        ["CategoryId"] = "1", ["Name"] = name, ["Ways"] = ways, ["MainWay"] = "online", ["ShopUrl"] = "https://soley.example.com",
        ["Worldwide"] = "true", ["Whatsapp"] = "+509 3412 3456", ["Email"] = "hi@soley.example.com", ["CountryCode"] = "HT",
    };

    private async Task<long> ListAsync(Dictionary<string, string> form, bool approve = true, params (string, string, byte[])[] files)
    {
        Assert.Equal("/en/account/stores", (await _owner.SubmitBusinessAsync("/en/account/stores/edit", form, files)).Location());
        var id = (long)(await Fans.ScalarAsync("select max(store_id) from fans.store"))!;
        if (approve) await ApproveAsync(id);
        return id;
    }

    private Task<HttpResponseMessage> ApproveAsync(long id) => _admin.SubmitFormAsync("/en/account",
        new() { ["id"] = id.ToString(), ["status"] = "active" }, "/en/moderation/stores?handler=set&tab=pending");

    private Task<HttpResponseMessage> PromoteAsync(string service, long target) =>
        _owner.SubmitFormAsync(Credits, new() { ["service"] = service, ["target"] = target.ToString() }, Credits + "?handler=Promote");

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    private async Task<int> RoundAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CreditRounds>().RunAsync();
    }

    [DbFact]
    public async Task While_credits_are_off_everything_stays_free_and_hidden()
    {
        await ListAsync(Shop(ways: "online chat quote"));
        Assert.Contains("id=\"way-chat\"", await Html(_anon, "/en/marketplace/1/soley-wear"));
        Assert.Equal(HttpStatusCode.NotFound, (await _owner.GetAsync(Credits)).StatusCode);
        Assert.DoesNotContain("/account/credits", await Html(_owner, "/en/account"));
        Assert.DoesNotContain("credit", await Html(_owner, "/en/account/stores/edit"));
        Assert.Contains("Listing your business is free.", await Html(_anon, "/en/marketplace"));
        await RoundAsync();
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.credit_entry"));
    }

    [DbFact]
    public async Task Every_active_fan_gets_10_welcome_credits_once()
    {
        await SwitchAsync();
        Assert.Contains("<strong>10</strong>", await Html(_owner, Credits));
        Assert.Contains("Welcome credits", await Html(_owner, Credits));
        Assert.Equal(10, await BalanceAsync());
        await SwitchAsync(false);
        await SwitchAsync();
        await Html(_owner, Credits);
        Assert.Equal(10, await BalanceAsync());
        Assert.Matches("href=\"/en/account/credits\"[\\s\\S]*?account-nav-count\">10<", await Html(_owner, "/en/account"));
        Assert.Contains("/en/sign-in", (await _anon.GetAsync(Credits)).Location());
    }

    [DbFact]
    public async Task A_listing_with_one_way_to_buy_is_free()
    {
        await SwitchAsync();
        await ListAsync(Shop());
        Assert.Contains("On the site, for free", await Html(_owner, Credits));
        Assert.Equal(10, await BalanceAsync());
        Assert.Contains("id=\"way-online\"", await Html(_anon, "/en/marketplace/1/soley-wear"));
    }

    [DbFact]
    public async Task Extra_ways_are_paid_on_approval_and_not_before_and_only_once()
    {
        await SwitchAsync();
        var id = await ListAsync(Shop(ways: "online chat"), approve: false);
        Assert.Equal(10, await BalanceAsync());
        Assert.Contains("Credits are used only once it is approved", await Html(_owner, Credits));
        await ApproveAsync(id);
        Assert.Equal(5, await BalanceAsync());
        await ApproveAsync(id);
        await RoundAsync();
        Assert.Equal(5, await BalanceAsync());
        Assert.Contains("Renews on 20 Jan 2027", await Html(_owner, Credits));
        Assert.Contains("id=\"way-chat\"", await Html(_anon, "/en/marketplace/1/soley-wear"));

        // Another way halfway through the month costs the days that are left: 15 of 30, so 3 credits.
        _factory.Time.SetUtcNow(Start.AddDays(15));
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", Shop(ways: "online chat quote"));
        Assert.Equal(2, await BalanceAsync());
        // Taking it away and putting it back in the same month is free.
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", Shop(ways: "online"));
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", Shop(ways: "online chat quote"));
        Assert.Equal(2, await BalanceAsync());
    }

    [DbFact]
    public async Task What_isnt_paid_for_is_hidden_until_there_are_enough_credits()
    {
        await SwitchAsync();
        await ListAsync(Shop(ways: "online chat quote"), true, ("Photos", "a.png", Png)); // 15 a month, 10 in hand
        Assert.Equal(10, await BalanceAsync());
        Assert.Contains("you need more credits", await Html(_owner, Credits));
        var page = await Html(_anon, "/en/marketplace/1/soley-wear");
        Assert.Contains("id=\"way-online\"", page);
        Assert.DoesNotContain("id=\"way-chat\"", page);
        Assert.DoesNotContain("/go/whatsapp", page);
        Assert.DoesNotContain("biz-gallery", page);
        Assert.DoesNotContain("Soley Wear", await Html(_anon, "/en/marketplace?way=chat"));
        Assert.Contains("Soley Wear", await Html(_anon, "/en/marketplace?way=online"));

        await GiveAsync(5);
        await RoundAsync();
        Assert.Equal(0, await BalanceAsync());
        page = await Html(_anon, "/en/marketplace/1/soley-wear");
        Assert.Contains("id=\"way-chat\"", page);
        Assert.Contains("biz-gallery", page);
        Assert.Contains("Soley Wear", await Html(_anon, "/en/marketplace?way=chat"));

        // The month is over and nothing is left: back to the free part, still on the site.
        _factory.Time.SetUtcNow(Start.AddDays(31));
        await RoundAsync();
        Assert.DoesNotContain("id=\"way-chat\"", await Html(_anon, "/en/marketplace/1/soley-wear"));
        Assert.Contains("Soley Wear", await Html(_anon, "/en/marketplace"));
    }

    [DbFact]
    public async Task A_listing_never_costs_more_than_30_a_month_and_renews()
    {
        await SwitchAsync();
        await GiveAsync(50);
        var all = Shop(ways: "visit online app book chat delivery remote quote");
        all["City"] = "Jacmel"; all["VisitMode"] = "place"; all["GooglePlayUrl"] = "https://play.google.com/store/apps/details?id=a.b"; all["Phone"] = "+50934123456";
        await ListAsync(all, true, ("Photos", "a.png", Png));
        Assert.Equal(30, await BalanceAsync()); // 60 - 30, though 7 ways and photos would add up to 40
        _factory.Time.SetUtcNow(Start.AddDays(30).AddMinutes(1));
        await RoundAsync();
        Assert.Equal(0, await BalanceAsync());
        Assert.Contains("id=\"way-remote\"", await Html(_anon, "/en/marketplace/1/soley-wear"));
    }

    [DbFact]
    public async Task Businesses_listed_before_the_switch_keep_everything_for_30_days()
    {
        await ListAsync(Shop(ways: "online chat quote"));
        await SwitchAsync();
        await RoundAsync();
        Assert.Contains("id=\"way-quote\"", await Html(_anon, "/en/marketplace/1/soley-wear"));
        Assert.Contains("Renews on 20 Jan 2027", await Html(_owner, Credits));
        Assert.Equal(10, await BalanceAsync());
    }

    [DbFact]
    public async Task Two_charges_at_the_same_time_take_the_credits_once()
    {
        await SwitchAsync();
        await ListAsync(Shop(ways: "online chat quote")); // takes all 10
        await Fans.ExecAsync("delete from fans.credit_plan");
        await GiveAsync(10);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Fans.ExecAsync("select fans.fn_public_credit_settle(1, @now)", ("now", Start))));
        Assert.Equal(0, await BalanceAsync());
        await GiveAsync(10);
        Task PromoteEightTimes(string service) => Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Fans.ExecAsync(
            "select p.* from fans.member m, fans.fn_public_credit_promote(m.member_id, @s, 1, @now) p where m.email = 'owner@example.com'", ("s", service), ("now", Start))));
        await PromoteEightTimes("home");
        Assert.Equal(10, await BalanceAsync()); // 25 is more than there is
        await PromoteEightTimes("featured");
        Assert.Equal(0, await BalanceAsync());
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.credit_promotion"));
    }

    [DbFact]
    public async Task A_featured_business_comes_first_in_its_category_for_7_days()
    {
        await SwitchAsync();
        await ListAsync(Shop("Older Shop"));
        _factory.Time.SetUtcNow(Start.AddHours(1));
        await ListAsync(Shop("Newer Shop"));
        static bool OlderFirst(string html) => html.IndexOf("<strong>Older Shop") < html.IndexOf("<strong>Newer Shop");
        Assert.False(OlderFirst(await Html(_anon, "/en/marketplace/shops")));
        Assert.Equal(Credits, (await PromoteAsync("featured", 1)).Location());
        Assert.Contains("Done! It runs from 21 Dec 2026 to 28 Dec 2026.", await Html(_owner, Credits));
        Assert.Equal(0, await BalanceAsync());
        var list = await Html(_anon, "/en/marketplace/shops");
        Assert.True(OlderFirst(list));
        Assert.Contains("Sponsored", list);
        Assert.False(OlderFirst(await Html(_anon, "/en/marketplace")));

        await PromoteAsync("featured", 2);
        Assert.Contains("You don’t have enough credits", await Html(_owner, Credits));
        _factory.Time.SetUtcNow(Start.AddDays(8));
        list = await Html(_anon, "/en/marketplace/shops");
        Assert.False(OlderFirst(list));
        Assert.DoesNotContain("Sponsored", list);
    }

    [DbFact]
    public async Task Only_your_own_listed_business_can_be_promoted_and_places_are_limited()
    {
        await SwitchAsync();
        await GiveAsync(200);
        var waiting = await ListAsync(Shop("Not Yet"), approve: false);
        await PromoteAsync("home", waiting);
        Assert.Contains("It must be on the site first", await Html(_owner, Credits));
        await _admin.SubmitFormAsync(Credits, new() { ["service"] = "home", ["target"] = waiting.ToString() }, Credits + "?handler=Promote");
        await PromoteAsync("full", waiting);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.credit_promotion"));
        Assert.Equal(210, await BalanceAsync());

        await ApproveAsync(waiting);
        for (var i = 0; i < 4; i++) await PromoteAsync("home", await ListAsync(Shop("Shop " + i)));
        await PromoteAsync("home", waiting);
        Assert.Contains("Every place is taken", await Html(_owner, Credits));
        Assert.Equal(110, await BalanceAsync());
        var home = await Html(_anon, "/en");
        Assert.Contains("home-banners", home);
        Assert.Contains("Sponsored", home);
        // The same business again: its second week starts when the first ends.
        await PromoteAsync("home", waiting + 1);
        Assert.Contains("from 28 Dec 2026 to 4 Jan 2027", await Html(_owner, Credits));
        _factory.Time.SetUtcNow(Start.AddDays(15));
        Assert.DoesNotContain("home-banners", await Html(_anon, "/en"));
    }

    [DbFact]
    public async Task A_promoted_event_is_at_the_top_of_the_events_page()
    {
        await SwitchAsync();
        await _owner.SubmitMultipartAsync("/en/account/events/edit", new()
        {
            ["Kind"] = "event", ["Title"] = "Rara in the Park", ["SiteId"] = "1", ["Start"] = "2027-03-20", ["Summary"] = "Rara.",
            ["Body"] = "2 pm.", ["CountryCode"] = "CA", ["City"] = "Montréal",
        });
        var id = (long)(await Fans.ScalarAsync("select event_id from fans.member_event"))!;
        await PromoteAsync("event", id);
        Assert.Contains("It must be on the site first", await Html(_owner, Credits));
        await Fans.ExecAsync("update public.tevent set review_status = 'published' where event_id = @id", ("id", id));
        Assert.DoesNotContain("Featured events", await Html(_anon, "/en/events"));
        await PromoteAsync("event", id);
        Assert.Equal(0, await BalanceAsync());
        var page = await Html(_anon, "/en/events");
        Assert.Contains("Featured events", page);
        Assert.Equal(page.IndexOf("Rara in the Park"), page.LastIndexOf("Rara in the Park"));
        _factory.Time.SetUtcNow(Start.AddDays(8));
        Assert.DoesNotContain("Featured events", await Html(_anon, "/en/events"));
    }

    [DbFact]
    public async Task A_mention_goes_in_the_next_weekly_email_only()
    {
        await SwitchAsync();
        await GiveAsync(50);
        await ListAsync(Shop());
        Assert.DoesNotContain("Mention in the weekly email", await Html(_owner, Credits));
        await PromoteAsync("newsletter", 1);
        Assert.Contains("isn’t being sent right now", await Html(_owner, Credits));
        Assert.Equal(60, await BalanceAsync());

        await Fans.ExecAsync("update fans.email_setting set enabled = true, mailing_address = 'PO Box 12, Toronto, ON M5V 1A1, Canada'");
        await PromoteAsync("newsletter", 1);
        Assert.Contains("It will be in the weekly email of 25 Dec 2026", await Html(_owner, Credits));
        Assert.Equal(45, await BalanceAsync());
        await PromoteAsync("newsletter", 1);
        Assert.Contains("weekly email of 1 Jan 2027", await Html(_owner, Credits));

        async Task<string?> WeeklyAsync(int day)
        {
            _factory.Time.SetUtcNow(new(2026, 12, day, 15, 0, 0, TimeSpan.Zero));
            using var scope = _factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<FanEmails>().SampleAsync("weekly", "x@example.com", "PO Box 12, Toronto"))?.Text;
        }
        await Fans.ExecAsync("insert into public.tnews (news_id, site_id, news_status, review_status, article_subcategory_id, published_at) values (9001, 1, 'published', 'published', 4, '2026-12-22');" +
            "insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_short_description, is_original_text) values (9001, 'en', 'News', 'x', true)");
        Assert.DoesNotContain("SPONSORED", await WeeklyAsync(23));
        var friday = await WeeklyAsync(25);
        Assert.Contains("SPONSORED", friday);
        Assert.Contains("Soley Wear", friday);
    }

    private async Task<(string Id, HttpResponseMessage Response)> BuyAsync(int pack)
    {
        var r = await _owner.SubmitFormAsync(Credits, new() { ["pack"] = pack.ToString() }, Credits + "?handler=Buy");
        return ((await Fans.ScalarAsync("select order_id from fans.credit_order order by created_at desc, order_id limit 1"))?.ToString() ?? "", r);
    }

    private static string Session(string order, int cents, string status = "paid", string currency = "usd") =>
        $$"""{"id":"cs_test_1","client_reference_id":"{{order}}","payment_status":"{{status}}","amount_subtotal":{{cents}},"amount_total":{{cents}},"currency":"{{currency}}","payment_intent":"pi_1"}""";

    private Task<HttpResponseMessage> HookAsync(string session, string type = "checkout.session.completed", string? secret = null, int age = 0)
    {
        var body = "{\"type\":\"" + type + "\",\"data\":{\"object\":" + session + "}}";
        var at = (_factory.Time.GetUtcNow().ToUnixTimeSeconds() - age).ToString();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/stripe/webhook") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", $"t={at},v1={StripePayments.Sign(secret ?? FakeStripe.WebhookSecret, at, body)}");
        return _anon.SendAsync(request);
    }

    [DbFact]
    public async Task A_pack_is_paid_on_stripe_and_gives_its_credits_once()
    {
        await SwitchAsync();
        await ListAsync(Shop(ways: "online chat quote"), true, ("Photos", "a.png", Png)); // waits for 15 credits
        var (order, r) = await BuyAsync(2);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_1", r.Location());
        var asked = _factory.Stripe.Asked.Single().Body;
        Assert.Contains("[unit_amount]=2500", asked);
        Assert.Contains("[currency]=usd", asked);
        Assert.DoesNotContain("owner@example.com", asked);
        Assert.Contains("checkout.stripe.com", (await _owner.GetAsync(Credits)).Headers.GetValues("Content-Security-Policy").Single());

        // Forged, old, unpaid, wrong amount or wrong currency: nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await HookAsync(Session(order, 2500), secret: "whsec_wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await HookAsync(Session(order, 2500), age: 900)).StatusCode);
        await HookAsync(Session(order, 2500, "unpaid"));
        await HookAsync(Session(order, 100));
        await HookAsync(Session(order, 2500, currency: "cad"));
        await HookAsync(Session(order, 2500), type: "charge.updated");
        Assert.Equal(10, await BalanceAsync());

        Assert.Equal(HttpStatusCode.OK, (await HookAsync(Session(order, 2500))).StatusCode);
        Assert.Equal(22, await BalanceAsync()); // 10 + 27, and the waiting listing took its 15
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => HookAsync(Session(order, 2500))));
        _factory.Stripe.CheckoutJson = Session(order, 2500);
        Assert.Equal(Credits, (await _owner.GetAsync(Credits + "?paid=cs_test_1")).Location());
        Assert.Contains("Your credits are here", await Html(_owner, Credits));
        Assert.Equal(22, await BalanceAsync());
        Assert.Contains("id=\"way-chat\"", await Html(_anon, "/en/marketplace/1/soley-wear"));
    }

    [DbFact]
    public async Task Coming_back_from_paying_gives_the_credits_even_without_the_message()
    {
        await SwitchAsync();
        var (order, _) = await BuyAsync(1);
        _factory.Stripe.CheckoutJson = Session(order, 1000, "unpaid");
        await _owner.GetAsync(Credits + "?paid=cs_test_1");
        Assert.Contains("isn’t confirmed yet", await Html(_owner, Credits));
        _factory.Stripe.CheckoutJson = Session(order, 1000);
        await _owner.GetAsync(Credits + "?paid=cs_test_1");
        Assert.Equal(20, await BalanceAsync());

        _factory.Stripe.Down = true;
        Assert.Equal(Credits + "#buy", (await BuyAsync(1)).Response.Location());
        Assert.Contains("Nothing was charged", await Html(_owner, Credits));
        Assert.Equal(HttpStatusCode.BadRequest, (await BuyAsync(99)).Response.StatusCode);
    }

    [DbFact]
    public async Task Owners_are_reminded_once_a_week_before_their_credits_run_short()
    {
        await SwitchAsync();
        await ListAsync(Shop(ways: "online chat quote"));
        Assert.Equal(0, await RoundAsync());
        _factory.Time.SetUtcNow(Start.AddDays(24));
        Assert.Equal(1, await RoundAsync());
        var mail = _factory.Email.Sent.Single();
        Assert.Equal("owner@example.com", mail.To);
        Assert.Contains("Your listings renew from 20 January 2027. They need 10 credits, and you have 0.", mail.Text);
        Assert.Contains("/en/account/credits", mail.Text);
        Assert.Equal(0, await RoundAsync());
    }

    [DbFact]
    public async Task A_fan_downloads_their_credits_and_is_told_that_deleting_loses_them()
    {
        await SwitchAsync();
        await BuyAsync(1);
        var data = await _owner.GetStringAsync("/en/account/data");
        Assert.Contains("\"kind\": \"welcome\"", data);
        Assert.Contains("\"usd_cents\": 1000", data);
        Assert.Contains("Your 10 credits are lost", await Html(_owner, "/en/account/delete"));
        await _owner.SubmitFormAsync("/en/account/delete", new() { ["ConfirmEmail"] = "owner@example.com" });
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.credit_entry"));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.credit_order where member_id is null"));
    }

    [DbFact]
    public async Task Owners_manage_credits_in_the_portal_and_other_admins_cant()
    {
        async Task<HttpClient> AdminAsync(string who, string password)
        {
            var c = _factory.Browser();
            await c.SubmitFormAsync("/admin/sign-in", new() { ["email"] = who, ["password"] = password });
            return c;
        }
        var owner = await AdminAsync("owner@example.com", "owner-pass-1");
        var html = await Html(owner, "/admin/credits");
        Assert.Contains("Switch credits on", html);
        await owner.SubmitFormAsync("/admin/credits", new() { ["enabled"] = "true" }, "/admin/credits?handler=switch");
        Assert.Contains("Credits are on.", await Html(owner, "/admin/credits"));
        await owner.SubmitFormAsync("/admin/credits", new() { ["code"] = "way", ["amount"] = "7" }, "/admin/credits?handler=price");
        await owner.SubmitFormAsync("/admin/credits", new() { ["id"] = "1", ["usd"] = "12.5", ["amount"] = "14" }, "/admin/credits?handler=pack");
        await owner.SubmitFormAsync("/admin/credits", new() { ["email"] = "Owner@Example.com", ["amount"] = "3", ["note"] = "Thanks" }, "/admin/credits?handler=adjust");
        var page = await Html(_owner, Credits);
        Assert.Contains("Each extra way is 7 credits a month", page);
        Assert.Contains("US$12.50", page);
        Assert.Contains("From Kreyol Music: Thanks", page);
        Assert.Equal(13, await BalanceAsync());
        await owner.SubmitFormAsync("/admin/credits", new() { ["email"] = "owner@example.com", ["amount"] = "-50", ["note"] = "Refund" }, "/admin/credits?handler=adjust");
        Assert.Contains("doesn't have that many", await Html(owner, "/admin/credits"));

        var editor = await AdminAsync("editor@example.com", "editor-pass-1");
        Assert.Equal("/admin", (await editor.GetAsync("/admin/credits")).Location());
    }

    [DbFact]
    public async Task The_page_and_form_work_in_every_language()
    {
        await SwitchAsync();
        await ListAsync(Shop(ways: "online chat"));
        await PromoteAsync("featured", 1);
        foreach (var lang in new[] { "en", "fr", "es", "pt", "ht", "zh", "ja" })
        {
            Assert.DoesNotContain("credits.", await Html(_owner, $"/{lang}/account/credits"));
            Assert.Contains("data-credit-cost", await Html(_owner, $"/{lang}/account/stores/edit"));
        }
    }

    [DbFact]
    public async Task The_script_runs_twice_and_its_rollback_puts_the_directory_back()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Database");
        await SwitchAsync();
        await ListAsync(Shop(ways: "online chat"));
        await Fans.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root, "030_credits.sql")));
        Assert.Equal(5, await BalanceAsync());
        await Fans.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root, "030_credits.down.sql")));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.fn_public_market_business_search_way(null, 1, null, null, null, 'chat', '', now(), 10, 0)"));
        Assert.Equal(true, await Fans.ScalarAsync("select fans.fn_public_market_status_set(1, 'suspended', null, now())"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from pg_proc p join pg_namespace n on n.oid = p.pronamespace where n.nspname = 'fans' and (p.proname like 'credit\\_%' or p.proname like 'fn\\_public\\_credit\\_%')"));
        await Fans.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root, "030_credits.sql")));
    }
}
