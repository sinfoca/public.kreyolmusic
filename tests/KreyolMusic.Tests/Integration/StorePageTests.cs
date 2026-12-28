using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class StorePageTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [DbFact]
    public async Task The_store_page_embeds_the_Ecwid_store_and_is_in_the_menu()
    {
        var c = _factory.Browser();
        var r = await c.GetAsync("/fr/store");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains("<title>Boutique Kreyol Music | Kreyol Music</title>", html);
        Assert.Contains("id=\"my-store-110307012\"", html);
        Assert.Contains("data-ecwid-store=\"110307012\"", html);
        Assert.Contains("data-lang=\"fr\"", html);
        Assert.Contains("/js/store.js", html);
        Assert.Contains("<a href=\"/fr/store\" aria-current=\"page\">Boutique</a>", html);
        // No inline script: Ecwid starts from our own file.
        Assert.DoesNotContain("xProductBrowser(", html);

        // Only the store page lets Ecwid's scripts and checkout in.
        var csp = r.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("https://*.ecwid.com", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        var home = await c.GetAsync("/en");
        var homeCsp = home.Headers.GetValues("Content-Security-Policy").Single();
        Assert.DoesNotContain("ecwid", homeCsp);
        Assert.Contains("script-src 'self';", homeCsp);
        var homeHtml = await home.Content.ReadAsStringAsync();
        Assert.Contains("<a href=\"/en/store\" aria-current=\"\">Store</a>".Replace(" aria-current=\"\"", ""), homeHtml);
        Assert.Contains("<a class=\"home-card card-store\" href=\"/en/store\">", homeHtml);
    }
}
