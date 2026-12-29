using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class BusinessTests : IAsyncLifetime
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

    private Task<HttpResponseMessage> Save(Dictionary<string, string> form, long? id = null) =>
        _owner.SubmitBusinessAsync(id is null ? "/en/account/stores/edit" : $"/en/account/stores/edit/{id}", form);

    private static Dictionary<string, string> Restaurant(string name = "Lakay Restaurant") => new()
    {
        ["CategoryId"] = "2", ["SubcategoryId"] = "201", ["Name"] = name, ["CountryCode"] = "CA", ["City"] = "Montréal",
        ["Address"] = "123 rue Saint-Denis", ["Phone"] = "+1 (514) 555-0199", ["Whatsapp"] = "+1 514 555 0199",
        ["MenuUrl"] = "lakay.example.com/menu", ["ShopUrl"] = "", ["SiteId"] = "0", ["Tagline"] = "Haitian griot and pikliz",
        ["Email"] = "lakay@example.com", ["Ways"] = "visit chat", ["MainWay"] = "visit",
    };

    private async Task Approve(long id) =>
        await _admin.SubmitFormAsync("/en/account", new() { ["id"] = id.ToString(), ["status"] = "active" },
            "/en/moderation/stores?handler=set&tab=pending");

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    [DbFact]
    public async Task A_restaurant_gets_the_buttons_of_its_ways_to_buy()
    {
        Assert.Equal("/en/account/stores", (await Save(Restaurant())).Location());
        Assert.Equal("+15145550199", await Fans.ScalarAsync("select phone from fans.store"));
        Assert.Equal("https://lakay.example.com/menu", await Fans.ScalarAsync("select menu_url from fans.store"));
        Assert.Equal("lakay@example.com", await Fans.ScalarAsync("select email from fans.store"));
        Assert.Contains("Food &amp; drink › Restaurants", await Html(_owner, "/en/account/stores"));
        await Approve(1);

        var page = await Html(_anon, "/en/marketplace/1/lakay-restaurant");
        Assert.Contains("Montréal, Canada", page);
        Assert.Contains("href=\"tel:&#x2B;15145550199\"", page);
        Assert.Contains("href=\"/en/marketplace/1/go/whatsapp\"", page);
        Assert.Contains("href=\"/en/marketplace/1/go/address\"", page);
        Assert.Contains("href=\"/en/marketplace/1/go/menu\"", page);
        Assert.Contains("See the menu", page);
        Assert.DoesNotContain("/go/website", page);
        Assert.Contains("mailto:lakay@example.com", page);
        Assert.Contains("href=\"/en/marketplace/food-drink/restaurants\"", page);

        Assert.Equal("https://wa.me/15145550199", (await _anon.GetAsync("/en/marketplace/1/go/whatsapp")).Location());
        Assert.StartsWith("https://www.google.com/maps/search/?api=1&query=123%20rue%20Saint-Denis",
            (await _anon.GetAsync("/en/marketplace/1/go/address")).Location());
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/1/go/booking")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/1/go/nope")).StatusCode);
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from fans.store_click"));
        Assert.Equal("whatsapp", await Fans.ScalarAsync("select action from fans.store_click order by click_id limit 1"));
    }

    [DbFact]
    public async Task Visitors_search_and_filter_the_directory()
    {
        await Save(Restaurant());
        await Save(new()
        {
            ["CategoryId"] = "5", ["SubcategoryId"] = "501", ["Name"] = "Hotel Jacmelien", ["CountryCode"] = "HT",
            ["City"] = "Jacmel", ["BookingUrl"] = "https://book.example.com/jacmelien", ["SiteId"] = "1", ["Ways"] = "book",
        });
        await Approve(1);
        await Approve(2);

        var all = await Html(_anon, "/en/marketplace");
        Assert.Contains("Lakay Restaurant", all);
        Assert.Contains("Hotel Jacmelien", all);
        Assert.Contains("2 businesses", all);

        var hotels = await Html(_anon, "/en/marketplace/hotels-travel");
        Assert.Contains("Hotel Jacmelien", hotels);
        Assert.DoesNotContain("Lakay Restaurant", hotels);
        Assert.Contains("<h1 class=\"page-title\">Hotels &amp; travel</h1>", hotels);
        Assert.Contains("href=\"/en/marketplace/hotels-travel/hotels\"", hotels);
        Assert.Contains("Hôtels", await Html(_anon, "/fr/marketplace/hotels-travel/hotels"));

        Assert.DoesNotContain("Hotel Jacmelien", await Html(_anon, "/en/marketplace?country=CA"));
        Assert.Contains("Lakay Restaurant", await Html(_anon, "/en/marketplace?q=griot"));
        Assert.Contains("Hotel Jacmelien", await Html(_anon, "/en/marketplace?q=jacmel"));
        Assert.DoesNotContain("Hotel Jacmelien", await Html(_anon, "/en/marketplace?q=griot"));
        Assert.DoesNotContain("Hotel Jacmelien", await Html(_anon, "/5/en/businesses"));
        Assert.Equal("/1/en/businesses/hotels-travel?country=HT",
            (await _anon.GetAsync("/1/en/businesses?category=hotels-travel&country=HT")).Location());

        // The search form's category menu becomes the path.
        var r = await _anon.GetAsync("/en/marketplace?q=jacmel&category=hotels-travel&country=HT");
        Assert.Equal("/en/marketplace/hotels-travel?country=HT&q=jacmel", r.Location());
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/no-such-category")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/en/marketplace/hotels-travel/restaurants")).StatusCode);
    }

    [DbFact]
    public async Task Bad_details_are_refused()
    {
        var f = Restaurant();
        f["CountryCode"] = "";
        Assert.Contains("choose the country", await (await Save(f)).Content.ReadAsStringAsync());
        f = Restaurant(); f["CategoryId"] = "99";
        Assert.Contains("choose a category", await (await Save(f)).Content.ReadAsStringAsync());
        f = Restaurant(); f["SubcategoryId"] = "501"; // a hotel type under food & drink
        Assert.Contains("choose a category", await (await Save(f)).Content.ReadAsStringAsync());
        f = Restaurant(); f["Phone"] = "call me";
        Assert.Contains("country code", await (await Save(f)).Content.ReadAsStringAsync());
        f = new() { ["CategoryId"] = "3", ["Name"] = "Silent DJ", ["CountryCode"] = "US" };
        Assert.Contains("at least one way", await (await Save(f)).Content.ReadAsStringAsync());
        // Every ticked way needs something a customer can use.
        foreach (var (way, says) in new[] { ("visit", "address or city"), ("online", "link to your shop"), ("app", "App Store or Google Play link"),
                     ("book", "booking link or a phone"), ("chat", "WhatsApp number"), ("delivery", "delivery link or a phone"),
                     ("remote", "link to book a call"), ("quote", "email address or a phone") })
        {
            f["Ways"] = way;
            Assert.Contains(says, WebUtility.HtmlDecode(await (await Save(f)).Content.ReadAsStringAsync()).Split("role=\"alert\">")[1].Split("</p>")[0]);
        }
        f["Ways"] = "app"; f["AppStoreUrl"] = "https://evil.example.com/app";
        Assert.Contains("apps.apple.com", (await (await Save(f)).Content.ReadAsStringAsync()).Split("role=\"alert\">")[1].Split("</p>")[0]);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.store"));
    }

    [DbFact]
    public async Task The_price_depends_on_category_and_country()
    {
        await Fans.ExecAsync("insert into fans.business_price values (2, '', 2000), (2, 'HT', 1000)");
        await Save(Restaurant("In Canada"));
        var f = Restaurant("In Haiti"); f["CountryCode"] = "HT";
        await Save(f);
        f = Restaurant("A shop"); f["CategoryId"] = "1"; f["SubcategoryId"] = ""; f["ShopUrl"] = "https://shop.example.com"; f["Ways"] = "online visit";
        await Save(f);
        Assert.Equal("2000,1000,3000", await Fans.ScalarAsync("select string_agg(monthly_price_cents::text, ',' order by store_id) from fans.store"));
        // Kept for later; listing is free for now, so owners are shown no price.
        var mine = await Html(_owner, "/en/account/stores");
        Assert.Contains("Listing your business is free.", mine);
        Assert.DoesNotContain("a month", mine);
    }

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    [DbFact]
    public async Task Owners_add_and_remove_gallery_photos()
    {
        var r = await _owner.SubmitBusinessAsync("/en/account/stores/edit", Restaurant(),
            ("Photos", "a.png", Png), ("Photos", "b.png", Png));
        Assert.Equal("/en/account/stores", r.Location());
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from fans.store_photo"));

        // Waiting for approval: the owner sees the photos, the public doesn't.
        Assert.Equal(HttpStatusCode.OK, (await _owner.GetAsync("/market/photo/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/market/photo/1")).StatusCode);
        await Approve(1);
        var page = await Html(_anon, "/en/marketplace/1/lakay-restaurant");
        Assert.Contains("src=\"/market/photo/1\"", page);
        Assert.Contains("src=\"/market/photo/2\"", page);
        var img = await _anon.GetAsync("/market/photo/2");
        Assert.Equal("image/png", img.Content.Headers.ContentType?.MediaType);

        // Remove one, refuse a file that isn't an image.
        r = await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", new(Restaurant()) { ["RemovePhotos"] = "1" });
        Assert.Equal("/en/account/stores", r.Location());
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.store_photo"));
        r = await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", Restaurant(), ("Photos", "x.svg", "<svg/>"u8.ToArray()));
        Assert.Contains("PNG, JPEG or WebP image of 1 MB", await r.Content.ReadAsStringAsync());

        // Ten at most.
        var many = Enumerable.Range(0, 10).Select(i => ("Photos", $"{i}.png", Png)).ToArray();
        r = await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", Restaurant(), many);
        Assert.Contains("up to 10 photos", await r.Content.ReadAsStringAsync());
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.store_photo"));
    }

    [DbFact]
    public async Task A_business_shows_one_youtube_or_vimeo_video()
    {
        var f = Restaurant(); f["VideoUrl"] = "https://youtu.be/dQw4w9WgXcQ?si=abc";
        await Save(f);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", await Fans.ScalarAsync("select video_url from fans.store"));
        await Approve(1);
        Assert.Contains("src=\"https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ\"", await Html(_anon, "/en/marketplace/1/lakay-restaurant"));

        f["VideoUrl"] = "vimeo.com/76979871";
        await Save(f, 1);
        Assert.Contains("src=\"https://player.vimeo.com/video/76979871?dnt=1\"", await Html(_anon, "/en/marketplace/1/lakay-restaurant"));

        f["VideoUrl"] = "https://example.com/video.mp4";
        Assert.Contains("YouTube or Vimeo video link", await (await Save(f, 1)).Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Saint_Martin_is_a_country_with_suggested_towns()
    {
        var form = await Html(_owner, "/en/account/stores/edit");
        Assert.Contains("<option value=\"MF\">Saint-Martin (French side)</option>", form);
        Assert.Contains("<option value=\"SX\">Sint Maarten (Dutch side)</option>", form);
        Assert.Contains("<datalist id=\"cities-MF\">", form);
        Assert.Contains("<option value=\"Marigot\"></option>", form);
        Assert.Contains("<option value=\"Philipsburg\"></option>", form);
        Assert.Contains("<datalist id=\"cities-HT\">", form);
        Assert.Contains("<option value=\"Cap-Haïtien\"></option>", form);

        var f = Restaurant(); f["CountryCode"] = "MF"; f["City"] = "Grand-Case";
        Assert.Equal("/en/account/stores", (await Save(f)).Location());
        await Approve(1);
        Assert.Contains("Grand-Case, Saint-Martin (French side)", await Html(_anon, "/en/marketplace?country=MF"));
        Assert.Contains("value=\"cities-MF\"".Replace("value", "list"), await Html(_owner, "/en/account/stores/edit/1"));
    }

    [DbFact]
    public async Task Visitors_pick_a_city_once_a_country_is_chosen()
    {
        await Save(Restaurant("Lakay Restaurant"));
        var b = Restaurant("Kay Manman"); b["City"] = " montréal "; await Save(b);
        var c = Restaurant("Toronto Griot"); c["City"] = "Toronto"; await Save(c);
        var d = Restaurant("Pending Place"); d["City"] = "Ottawa"; await Save(d);
        await Approve(1); await Approve(2); await Approve(3);

        Assert.DoesNotContain("id=\"biz-city\"", await Html(_anon, "/en/marketplace"));
        var ca = await Html(_anon, "/en/marketplace?country=CA");
        Assert.Contains("<option value=\"\">All cities</option>", ca);
        Assert.Contains(">Montréal (2)</option>", ca);
        Assert.Contains(">Toronto (1)</option>", ca);
        Assert.DoesNotContain("Ottawa (", ca); // not listed yet

        var mtl = await Html(_anon, "/en/marketplace/food-drink?country=CA&city=montr%C3%A9al");
        Assert.Contains("Lakay Restaurant", mtl);
        Assert.Contains("Kay Manman", mtl);
        Assert.DoesNotContain("Toronto Griot", mtl);
        Assert.Contains("Montréal · Canada", mtl);
        Assert.Contains("selected=\"selected\">Montréal (2)</option>", mtl);
        Assert.Contains("href=\"/en/marketplace/food-drink/restaurants?country=CA&amp;city=Montr%C3%A9al\"", mtl);

        Assert.Equal("/en/marketplace/food-drink?country=CA&city=Toronto",
            (await _anon.GetAsync("/en/marketplace?category=food-drink&country=CA&city=Toronto")).Location());
        Assert.Contains("Lakay Restaurant", await Html(_anon, "/en/marketplace?city=Toronto")); // no country: ignored
    }

    [DbFact]
    public async Task Businesses_show_on_a_map_from_their_address_or_their_own_pin()
    {
        _factory.Geocoder.Places["123 rue Saint-Denis|Montréal|CA"] = new(45.515, -73.5617);
        _factory.Geocoder.Places["|Toronto|CA"] = new(43.6532, -79.3832);
        await Save(Restaurant());
        var t = Restaurant("Toronto Griot"); t["City"] = "Toronto"; t["Address"] = ""; await Save(t);
        var p = Restaurant("Pinned Place"); p["Latitude"] = "46.8139"; p["Longitude"] = "-71.208"; p["PinMoved"] = "true";
        await Save(p);
        var n = Restaurant("Nowhere Inn"); n["Address"] = "Unknown road"; await Save(n);
        await Save(Restaurant("Not Approved"));
        await Approve(1); await Approve(2); await Approve(3); await Approve(4);

        Assert.Equal(45.515, await Fans.ScalarAsync("select latitude from fans.store where store_id = 1"));
        Assert.Equal(43.6532, await Fans.ScalarAsync("select latitude from fans.store where store_id = 2"));
        Assert.Equal(46.8139, await Fans.ScalarAsync("select latitude from fans.store where store_id = 3"));
        Assert.Equal(DBNull.Value, await Fans.ScalarAsync("select latitude from fans.store where store_id = 4"));

        var list = await Html(_anon, "/en/marketplace/food-drink?country=CA");
        Assert.Contains("href=\"/en/marketplace/food-drink?country=CA&amp;view=map\"", list);
        Assert.Contains("Nowhere Inn", list); // the list shows everything

        var map = await Html(_anon, "/en/marketplace/food-drink?country=CA&view=map");
        Assert.Contains("3 businesses on the map", map);
        Assert.Contains("\"n\":\"Lakay Restaurant\",\"u\":\"/en/marketplace/1/lakay-restaurant\",\"k\":\"Restaurants\",\"w\":\"Montréal, Canada\"".Replace("é", "\\u00E9"), map);
        Assert.Contains("\"a\":46.8139,\"o\":-71.208", map);
        Assert.DoesNotContain("Nowhere Inn", map);
        Assert.DoesNotContain("Not Approved", map);
        Assert.Contains("<input type=\"hidden\" name=\"view\" value=\"map\" />", map);
        Assert.Contains("href=\"/en/marketplace/food-drink/restaurants?country=CA&amp;view=map\"", map);
        Assert.Contains("/lib/leaflet/leaflet.js", map);
        Assert.Contains("1 business on the map", await Html(_anon, "/en/marketplace?country=CA&city=Toronto&view=map"));
        Assert.Equal("/en/marketplace/food-drink?country=CA&view=map",
            (await _anon.GetAsync("/en/marketplace?category=food-drink&country=CA&view=map")).Location());

        var r = await _anon.GetAsync("/en/marketplace?view=map");
        Assert.Contains("https://tile.openstreetmap.org", r.Headers.GetValues("Content-Security-Policy").Single());
    }

    [DbFact]
    public async Task The_pin_follows_the_address_unless_the_owner_placed_it()
    {
        _factory.Geocoder.Places["123 rue Saint-Denis|Montréal|CA"] = new(45.515, -73.5617);
        _factory.Geocoder.Places["1 rue Jarry|Montréal|CA"] = new(45.54, -73.62);
        await Save(Restaurant());
        var edit = await Html(_owner, "/en/account/stores/edit/1");
        Assert.Contains("data-lat=\"45.515\"", edit);
        Assert.Contains("data-lng=\"-73.5617\"", edit);

        // Saving again with the same address doesn't ask again.
        var asked = _factory.Geocoder.Asked.Count;
        await Save(Restaurant(), 1);
        Assert.Equal(asked, _factory.Geocoder.Asked.Count);

        // A new address moves the pin; an address that can't be found clears it.
        var f = Restaurant(); f["Address"] = "1 rue Jarry"; await Save(f, 1);
        Assert.Equal(45.54, await Fans.ScalarAsync("select latitude from fans.store"));
        f["Address"] = "Nowhere"; await Save(f, 1);
        Assert.Equal(DBNull.Value, await Fans.ScalarAsync("select latitude from fans.store"));

        // The owner's own pin wins, and stays when the address changes later without moving it.
        f["Latitude"] = "45.5"; f["Longitude"] = "-73.6"; f["PinMoved"] = "true"; await Save(f, 1);
        Assert.Equal(45.5, await Fans.ScalarAsync("select latitude from fans.store"));
        // A pin out of range is ignored.
        f["Latitude"] = "200"; await Save(f, 1);
        Assert.Equal(45.5, await Fans.ScalarAsync("select latitude from fans.store"));
        // Works whatever the page language (decimal point, not comma).
        var fr = new Dictionary<string, string>(f) { ["Latitude"] = "45.25" };
        await _owner.SubmitBusinessAsync("/fr/account/stores/edit/1", fr);
        Assert.Equal(45.25, await Fans.ScalarAsync("select latitude from fans.store"));
    }
}
