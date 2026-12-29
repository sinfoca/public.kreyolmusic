using System.Net;

namespace KreyolMusic.Tests.Integration;

/// <summary>The directory's ways to buy: app-only and online-only businesses, the filter and the main button.</summary>
public sealed class WaysToBuyTests : IAsyncLifetime
{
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
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<long> List(Dictionary<string, string> form)
    {
        var r = await _owner.SubmitBusinessAsync("/en/account/stores/edit", form);
        Assert.Equal("/en/account/stores", r.Location());
        var id = (long)(await Fans.ScalarAsync("select max(store_id) from fans.store"))!;
        await _admin.SubmitFormAsync("/en/account", new() { ["id"] = id.ToString(), ["status"] = "active" },
            "/en/moderation/stores?handler=set&tab=pending");
        return id;
    }

    private static Dictionary<string, string> App() => new()
    {
        ["CategoryId"] = "7", ["Name"] = "Voye Lajan", ["Ways"] = "app", ["Worldwide"] = "true",
        ["AppStoreUrl"] = "https://apps.apple.com/ca/app/voye/id123456", ["GooglePlayUrl"] = "play.google.com/store/apps/details?id=com.voye",
    };

    private static Dictionary<string, string> OnlineShop() => new()
    {
        ["CategoryId"] = "1", ["Name"] = "Soley Wear", ["Ways"] = "online", ["ShopUrl"] = "https://soley.example.com",
        ["Worldwide"] = "false", ["Serves"] = "CA US",
    };

    private static Dictionary<string, string> Barber() => new()
    {
        ["CategoryId"] = "6", ["Name"] = "Fresh Cuts", ["Ways"] = "visit book", ["MainWay"] = "book", ["CountryCode"] = "HT",
        ["City"] = "Jacmel", ["Address"] = "1 rue du Commerce", ["Phone"] = "+509 3412 3456",
    };

    private async Task<string> Html(string url)
    {
        var r = await _anon.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task An_app_needs_no_address_and_opens_in_the_app_stores()
    {
        await List(App());
        var list = await Html("/en/marketplace");
        Assert.Contains("App only, available worldwide", list);
        Assert.Contains("href=\"/en/marketplace/1/voye-lajan#ways\"", list); // two stores: the page lets the customer pick

        var page = await Html("/en/marketplace/1/voye-lajan");
        Assert.Contains("href=\"#way-app\">Get the app</a>", page);
        Assert.DoesNotContain("/go/address", page);
        Assert.Equal("https://apps.apple.com/ca/app/voye/id123456", (await _anon.GetAsync("/en/marketplace/1/go/appstore")).Location());
        Assert.Equal("https://play.google.com/store/apps/details?id=com.voye", (await _anon.GetAsync("/en/marketplace/1/go/googleplay")).Location());
        Assert.Empty(_factory.Geocoder.Asked); // no place, so no pin
        Assert.Contains("0 businesses on the map", await Html("/en/marketplace?view=map"));

        // With one store, the card's button opens it straight away.
        var one = App(); one["Name"] = "Only Android"; one.Remove("AppStoreUrl");
        await List(one);
        Assert.Contains("href=\"/en/marketplace/2/go/googleplay\"", await Html("/en/marketplace"));
    }

    [DbFact]
    public async Task Visitors_filter_by_how_they_want_to_buy()
    {
        await List(App());
        await List(OnlineShop());
        await List(Barber());

        var apps = await Html("/en/marketplace?way=app");
        Assert.Contains("Voye Lajan", apps);
        Assert.DoesNotContain("Soley Wear", apps);
        Assert.DoesNotContain("Fresh Cuts", apps);
        Assert.Contains("<h1 class=\"page-title\">Business directory · Mobile app</h1>", apps);
        Assert.Contains("<input type=\"hidden\" name=\"way\" value=\"app\" />", apps);
        Assert.Contains("href=\"/en/marketplace/shops?way=app\"", apps); // the other filters keep it
        Assert.Contains("href=\"/en/marketplace?way=visit\"", apps);
        Assert.Contains("Fresh Cuts", await Html("/en/marketplace?way=visit"));
        Assert.Contains("3 businesses", await Html("/en/marketplace?way=nope")); // unknown: ignored
        Assert.Equal("/en/marketplace/shops?country=CA&way=online",
            (await _anon.GetAsync("/en/marketplace?category=shops&country=CA&way=online")).Location());

        // A country also finds what sells there at a distance.
        var canada = await Html("/en/marketplace?country=CA");
        Assert.Contains("Voye Lajan", canada);
        Assert.Contains("Soley Wear", canada);
        Assert.Contains("Online only, available in 2 countries", canada);
        Assert.DoesNotContain("Fresh Cuts", canada);
        var haiti = await Html("/en/marketplace?country=HT");
        Assert.Contains("Fresh Cuts", haiti);
        Assert.Contains("Voye Lajan", haiti);
        Assert.DoesNotContain("Soley Wear", haiti);
        Assert.DoesNotContain("Voye Lajan", await Html("/en/marketplace?country=HT&city=Jacmel")); // a city: only what is there
    }

    [DbFact]
    public async Task The_main_button_is_the_way_the_owner_picked()
    {
        await List(Barber());
        // Booking without a link: customers call.
        Assert.Contains("class=\"button accent biz-main\" href=\"tel:+50934123456\"", await Html("/en/marketplace/1/fresh-cuts"));
        Assert.Contains(">Book now</a>", await Html("/en/marketplace/1/fresh-cuts"));

        var f = Barber(); f["BookingUrl"] = "https://book.example.com/fresh";
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", f);
        Assert.Contains("href=\"/en/marketplace/1/go/booking\"", await Html("/en/marketplace"));

        // A way that is no longer ticked can't stay the main one, and its details go.
        f["Ways"] = "visit";
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", f);
        Assert.Equal("visit", await Fans.ScalarAsync("select main_way from fans.store"));
        Assert.Equal(DBNull.Value, await Fans.ScalarAsync("select booking_url from fans.store"));
    }

    [DbFact]
    public async Task A_business_that_travels_keeps_its_address_private()
    {
        _factory.Geocoder.Places["1 rue du Commerce|Jacmel|HT"] = new(18.234, -72.535);
        await List(Barber());
        Assert.Equal(18.234, await Fans.ScalarAsync("select latitude from fans.store"));
        var f = Barber(); f["VisitMode"] = "travel";
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", f);
        Assert.Equal(DBNull.Value, await Fans.ScalarAsync("select address from fans.store"));
        Assert.Equal(DBNull.Value, await Fans.ScalarAsync("select latitude from fans.store"));
        var page = await Html("/en/marketplace/1/fresh-cuts");
        Assert.Contains("Comes to you around Jacmel, Haiti", page);
        Assert.DoesNotContain("rue du Commerce", page);
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/1/go/address")).StatusCode);
    }

    [DbFact]
    public async Task A_market_stall_sends_directions_to_its_pin_and_shows_its_days()
    {
        Dictionary<string, string> stall = new()
        {
            ["CategoryId"] = "1", ["SubcategoryId"] = "102", ["Name"] = "Atizay Marie", ["Ways"] = "visit", ["CountryCode"] = "HT",
            ["City"] = "Jacmel", ["Address"] = "Stall 14, Iron Market", ["Hours"] = " Saturdays, 8 to 2 ",
        };
        await List(stall);
        // No pin yet: the address is searched.
        Assert.StartsWith("https://www.google.com/maps/search/?api=1&query=Stall%2014", (await _anon.GetAsync("/en/marketplace/1/go/address")).Location());
        Assert.Contains("Saturdays, 8 to 2</span>", await Html("/en/marketplace"));
        Assert.Contains("<strong>Days and hours:</strong> Saturdays, 8 to 2</p>", await Html("/en/marketplace/1/atizay-marie"));

        const string pin = "https://www.google.com/maps/search/?api=1&query=18.2341%2C-72.5353";
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1",
            new(stall) { ["Latitude"] = "18.2341", ["Longitude"] = "-72.5353", ["PinMoved"] = "true" });
        Assert.Equal(pin, (await _anon.GetAsync("/en/marketplace/1/go/address")).Location());

        // Moving to another stall in the same market keeps the pin; another town doesn't.
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", new(stall) { ["Address"] = "Stall 15, Iron Market" });
        Assert.Equal(pin, (await _anon.GetAsync("/en/marketplace/1/go/address")).Location());
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", new(stall) { ["City"] = "Les Cayes" });
        Assert.Contains("Les%20Cayes", (await _anon.GetAsync("/en/marketplace/1/go/address")).Location());
    }

    [DbFact]
    public async Task Social_pages_are_accepted_by_name_and_shown_as_chat()
    {
        await List(new()
        {
            ["CategoryId"] = "2", ["Name"] = "Gato Manman", ["Ways"] = "chat", ["CountryCode"] = "HT",
            ["InstagramUrl"] = "@gato.manman", ["FacebookUrl"] = "m.facebook.com/gatomanman",
        });
        Assert.Equal("https://www.instagram.com/gato.manman", (await _anon.GetAsync("/en/marketplace/1/go/instagram")).Location());
        Assert.Equal("https://www.facebook.com/gatomanman", (await _anon.GetAsync("/en/marketplace/1/go/facebook")).Location());
    }

    [DbFact]
    public async Task Businesses_listed_before_get_their_ways_from_their_details()
    {
        await List(Barber());
        await List(OnlineShop());
        // As they were before the update: no ways yet.
        var root = Path.Combine(AppContext.BaseDirectory, "Database");
        await Fans.ExecAsync("""
            alter table fans.store drop constraint store_ways, alter column ways drop not null, alter column ways drop default;
            update fans.store set ways = null, main_way = 'quote', visit_mode = null;
            """);
        await Fans.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root, "021_ways_to_buy.sql")));
        await Fans.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root, "021_ways_to_buy.sql"))); // safe to run twice
        Assert.Equal("{visit}|visit|place", await Fans.ScalarAsync(
            "select ways::text || '|' || main_way || '|' || visit_mode from fans.store where store_id = 1"));
        Assert.Equal("{online}|online", await Fans.ScalarAsync("select ways::text || '|' || main_way from fans.store where store_id = 2"));
    }
}
