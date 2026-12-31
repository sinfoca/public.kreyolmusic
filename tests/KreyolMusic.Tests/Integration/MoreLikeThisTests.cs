using System.Net;

namespace KreyolMusic.Tests.Integration;

/// <summary>Share buttons, recipe data and "More like this" under articles and events.</summary>
public sealed class MoreLikeThisTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _client = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<string> Html(string url)
    {
        var r = await _client.GetAsync(url);
        if (r.StatusCode == HttpStatusCode.MovedPermanently) r = await _client.GetAsync(r.Location());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    private static string More(string html)
    {
        var from = html.IndexOf("more-like-this", StringComparison.Ordinal);
        return html[from..html.IndexOf("</section>", from, StringComparison.Ordinal)];
    }

    [DbFact]
    public async Task Article_has_share_buttons_and_leads_to_others_and_a_song()
    {
        var html = await Html("/en/news/1538");
        Assert.Contains("https://wa.me/?text=Makaya", html);
        Assert.Contains("data-url=\"http://localhost/en/news/1538/makaya-the-sacred-power-of-leaves\"", html);
        Assert.Contains("\"@type\":\"NewsArticle\"", html);

        var more = More(html);
        Assert.Contains("/en/news/1700/", more); // same culture
        Assert.Contains("/en/news/1372/", more); // same subject elsewhere
        Assert.Contains("/en/music/releases/", more);
        Assert.DoesNotContain("/news/1538/", more); // not itself
        Assert.DoesNotContain("/news/1600/", more); // not published
        Assert.Contains("À découvrir aussi", WebUtility.HtmlDecode(await Html("/fr/news/1538")));
    }

    [DbFact]
    public async Task Recipe_is_labelled_as_one_and_leads_to_the_music_of_its_culture()
    {
        await Fans.ExecAsync("update public.tnews set news_media = 'i', news_media_content = 'kreyolmusic/img/poulet.jpg' where news_id = 1700");
        await Fans.ExecAsync("""
            update public.tnews_localized set nl_description = '<p><strong>Portions :</strong> 4</p><h2>Ingrédients</h2><ul><li>1 poulet</li></ul><h2>Préparation</h2><ol><li>Cuire.</li></ol>'
            where news_id = 1700
            """);
        var html = await Html("/fr/news/1700");
        Assert.Contains("\"@type\":\"Recipe\"", html);
        Assert.Contains("\"recipeYield\":\"4\"", html);
        Assert.Contains("\"recipeCuisine\":\"Haiti\"", html);
        Assert.DoesNotContain("NewsArticle", html);
        Assert.Contains("/fr/news/1538/", More(html));
        Assert.Contains("Musique et danse", More(html));
    }

    [DbFact]
    public async Task Event_leads_to_the_next_events_articles_and_the_radio()
    {
        var more = More(await Html("/en/events/69"));
        Assert.Contains("/en/events/70/", more);
        Assert.DoesNotContain("/en/events/69/", more);
        Assert.DoesNotContain("/en/events/65/", more); // over
        Assert.Contains("/en/news/", more);
        Assert.Contains("href=\"/en/radio\"", more);
    }
}
