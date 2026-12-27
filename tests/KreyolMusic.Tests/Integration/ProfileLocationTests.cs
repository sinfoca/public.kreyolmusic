using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class ProfileLocationTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _fan = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<string> Html(string url)
    {
        var r = await _fan.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    private Task<HttpResponseMessage> Save(Dictionary<string, string> extra)
    {
        var form = new Dictionary<string, string> { ["DisplayName"] = "Fan", ["PreferredLang"] = "en", ["SiteId"] = "" };
        foreach (var (k, v) in extra) form[k] = v;
        return _fan.SubmitFormAsync("/en/join", form);
    }

    [DbFact]
    public async Task Fans_add_their_country_province_city_and_time_zone()
    {
        var form = await Html("/en/join");
        Assert.Contains("<optgroup label=\"Canada\" data-country=\"CA\">", form);
        Assert.Contains("<option value=\"Ontario\">Ontario</option>", form);
        Assert.Contains("<option value=\"Artibonite\">Artibonite</option>", form);
        Assert.Contains("<option value=\"America/Toronto\">Toronto (UTC", form);
        Assert.Contains("<datalist id=\"cities-HT\">", form);
        Assert.DoesNotContain("name=\"AcceptTerms\"", form); // already accepted when joining

        Assert.Equal("/en/account", (await Save(new()
        {
            ["CountryCode"] = "CA", ["Region"] = "ontario", ["City"] = " Toronto ", ["TimeZone"] = "America/Toronto",
        })).Location());
        Assert.Equal("CA|Ontario|Toronto|America/Toronto", await Fans.ScalarAsync(
            "select concat_ws('|', country_code, region, city, time_zone) from fans.member where email = 'fan@example.com'"));

        var account = await Html("/en/account");
        Assert.Contains("<dd>Toronto, Ontario, Canada</dd>", account);
        Assert.Contains("<dd>Toronto (UTC", account);

        form = await Html("/en/join");
        Assert.Contains("<option value=\"Ontario\" selected=\"selected\">Ontario</option>", form);
        Assert.Contains("<option value=\"America/Toronto\" selected=\"selected\">", form);
        Assert.Contains("value=\"Toronto\"", form);
    }

    [DbFact]
    public async Task Unknown_places_are_left_out_and_everything_is_optional()
    {
        // A province of another country, a made-up zone: dropped, the rest kept.
        Assert.Equal("/en/account", (await Save(new()
        {
            ["CountryCode"] = "HT", ["Region"] = "Ontario", ["City"] = "Jacmel", ["TimeZone"] = "Mars/Olympus",
        })).Location());
        Assert.Equal("HT|Jacmel", await Fans.ScalarAsync(
            "select concat_ws('|', country_code, region, city, time_zone) from fans.member where email = 'fan@example.com'"));

        Assert.Equal("/en/account", (await Save(new() { ["CountryCode"] = "", ["City"] = "Jacmel" })).Location());
        Assert.Equal("", await Fans.ScalarAsync(
            "select concat_ws('|', country_code, region, city, time_zone) from fans.member where email = 'fan@example.com'"));
        Assert.DoesNotContain("Lives in", await Html("/en/account"));
    }

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    [DbFact]
    public async Task Fans_set_a_photo_shown_as_their_avatar_and_pick_favourite_music()
    {
        var id = (Guid)(await Fans.ScalarAsync("select member_id from fans.member where email = 'fan@example.com'"))!;
        var avatar = $"/fans/avatar/{id:N}";
        var anon = _factory.Browser();

        // No photo yet: a circle with the initial.
        var r = await anon.GetAsync(avatar);
        Assert.Equal("image/svg+xml", r.Content.Headers.ContentType?.MediaType);
        Assert.Contains(">F</text>", await r.Content.ReadAsStringAsync());

        var form = await Html("/en/join");
        Assert.Contains("enctype=\"multipart/form-data\"", form);
        Assert.Contains("value=\"konpa\"", form);
        Assert.DoesNotContain("name=\"RemovePhoto\"", form);

        var fields = new Dictionary<string, string> { ["DisplayName"] = "Fan", ["PreferredLang"] = "en", ["SiteId"] = "" };
        var save = await _fan.SubmitMultipartAsync("/en/join", fields, [("Photo", "me.png", Png)],
            [("FavoriteGenres", "konpa"), ("FavoriteGenres", "rasin"), ("FavoriteGenres", "not-a-genre")]);
        Assert.Equal("/en/account", save.Location());
        r = await anon.GetAsync(avatar);
        Assert.Equal("image/png", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await r.Content.ReadAsByteArrayAsync());
        Assert.Equal("{konpa,rasin}", await Fans.ScalarAsync("select genres::text from fans.member where email = 'fan@example.com'"));

        var account = await Html("/en/account");
        Assert.Contains("<dd>Konpa, Rasin</dd>", account);
        Assert.Contains($"src=\"{avatar}\"", account);
        Assert.Contains("name=\"RemovePhoto\"", await Html("/en/join"));

        // Not an image: refused, nothing changes.
        var bad = await _fan.SubmitMultipartAsync("/en/join", fields, ("Photo", "x.png", "not an image"u8.ToArray()));
        Assert.Contains("The photo must be", await bad.Content.ReadAsStringAsync());

        // Remove the photo and the genres.
        fields["RemovePhoto"] = "true";
        await _fan.SubmitMultipartAsync("/en/join", fields);
        Assert.Equal("image/svg+xml", (await anon.GetAsync(avatar)).Content.Headers.ContentType?.MediaType);
        Assert.Equal(DBNull.Value, await Fans.ScalarAsync("select genres from fans.member where email = 'fan@example.com'"));
    }
}
