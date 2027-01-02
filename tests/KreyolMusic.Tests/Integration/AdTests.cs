using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

public sealed class AdTests : IAsyncLifetime
{
    private const string Makaya = "/news/1538/";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        await RunAsync("""
            update public.tnews_localized set nl_description = repeat('<p>' || repeat('word ', 100) || '</p>', 8) where news_id = 1538;
            """);
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task RunAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private HttpClient WithAds() => _factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("Ads:Enabled", "true");
        b.UseSetting("Ads:MiddleSlot", "1111111111");
        b.UseSetting("Ads:EndSlot", "2222222222");
    }).CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost") });

    private static int Ads(string html) => Regex.Count(html, "class=\"adsbygoogle\"");
    private static string Csp(HttpResponseMessage r) => r.Headers.GetValues("Content-Security-Policy").Single();

    [DbFact]
    public async Task Ads_txt_names_the_account_even_while_ads_are_off()
    {
        var client = _factory.Browser();
        Assert.Equal("google.com, pub-8788007656423428, DIRECT, f08c47fec0942fa0\n", await client.GetStringAsync("/ads.txt"));
        Assert.True((await client.SendAsync(new(HttpMethod.Head, "/ads.txt"))).IsSuccessStatusCode);
    }

    [DbFact]
    public async Task Without_the_setting_pages_ask_nothing_of_google()
    {
        var r = await _factory.CreateClient().GetAsync("/en" + Makaya);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Equal(0, Ads(html));
        Assert.DoesNotContain("ads.js", html);
        Assert.DoesNotContain("nonce", html);
        Assert.Contains("script-src 'self';", Csp(r));
    }

    [DbFact]
    public async Task A_long_article_has_two_labelled_ads_and_every_script_may_run()
    {
        var client = WithAds();
        var r = await client.GetAsync("/fr" + Makaya);
        var html = System.Net.WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
        Assert.Equal(2, Ads(html));
        Assert.Equal(2, Regex.Count(html, "<p class=\"ad-label\">Publicités</p>"));
        Assert.Contains("data-client=\"ca-pub-8788007656423428\" data-personalized=\"0\"", html);
        Assert.DoesNotContain("googlesyndication", html); // ads.js asks for it, except in Quebec
        Assert.Contains("data-adtest=\"on\"", html); // never real ads in tests
        var nonce = Regex.Match(Csp(r), "'nonce-([^']+)' 'strict-dynamic'").Groups[1].Value;
        Assert.NotEmpty(nonce);
        Assert.Equal(Regex.Count(html, "<script"), Regex.Count(html, "<script[^>]* nonce=\"" + Regex.Escape(nonce) + "\""));
        Assert.DoesNotContain(nonce, Csp(await client.GetAsync("/fr" + Makaya))); // another code each time
    }

    [DbFact]
    public async Task Creole_automatic_translations_short_articles_and_other_pages_have_none()
    {
        await RunAsync("""
            insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_description, is_original_text)
              select 1538, 'ht', 'Makaya', nl_description, false from public.tnews_localized where news_id = 1538 and nl_lang = 'en';
            insert into fans.translation (kind, item_id, lang, status, source_hash, result_hash, claimed_at, updated_at)
              values ('news', '1538', 'fr', 'done', 'x', fans.fn_public_translation_row_hash('news', '1538', 'fr'), now(), now());
            """);
        var client = WithAds();
        foreach (var url in new[] { "/ht" + Makaya, "/fr" + Makaya, "/en/news/1372/", "/en", "/en/news", "/en/events", "/en/community", "/en/radio", "/en/sign-in" })
        {
            var html = await client.GetStringAsync(url);
            Assert.True(Ads(html) == 0 && !html.Contains("ads.js"), url);
        }
        Assert.Equal(2, Ads(await client.GetStringAsync("/en" + Makaya)));
    }
}
