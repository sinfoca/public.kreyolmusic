using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class SearchPageTests : IAsyncLifetime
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
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    [DbFact]
    public async Task Empty_search_shows_the_form_and_is_not_indexed()
    {
        var html = await Html("/en/search");
        Assert.Contains("<title>Search | Kreyol Music</title>", html);
        Assert.Contains("<meta name=\"robots\" content=\"noindex\" />", html);
        Assert.Contains("id=\"site-q\"", html);
        Assert.DoesNotContain("id=\"search-news\"", html);
    }

    [DbFact]
    public async Task Every_page_links_to_search()
    {
        var html = await Html("/fr/news");
        Assert.Contains("class=\"nav-search\" href=\"/fr/search\"", html);
    }

    [DbFact]
    public async Task Finds_stories_and_events_in_the_page_language()
    {
        var html = await Html("/fr/search?q=makaya");
        Assert.Contains("Résultats pour « makaya »", html);
        Assert.Contains("id=\"search-news\"", html);
        Assert.Contains("Makaya : Le pouvoir sacré des feuilles", html);
        Assert.Contains("href=\"/fr/news/1538/", html);
        Assert.Contains("id=\"search-events\"", html);
        Assert.Contains("Makaya season", html);
        Assert.DoesNotContain("id=\"search-artists\"", html);
        Assert.DoesNotContain("id=\"search-music\"", html);
    }

    [DbFact]
    public async Task Finds_artists_and_releases_by_title_track_or_credited_artist()
    {
        var html = await Html("/en/search?q=dug");
        Assert.Contains("id=\"search-artists\"", html);
        Assert.Contains("href=\"/en/artists/5/dug-g\"", html);
        Assert.Contains("id=\"search-music\"", html);
        Assert.Contains("/en/music/releases/127/", html);

        var pou = await Html("/en/search?q=lawon");
        Assert.Contains("/en/music/releases/100/pou-2022", pou);
    }

    [DbFact]
    public async Task Hidden_content_is_never_found()
    {
        foreach (var q in new[] { "Draft article", "Deleted show", "Unreleased song", "Removed song" })
        {
            var html = await Html("/en/search?q=" + Uri.EscapeDataString(q));
            Assert.Contains("Nothing found for", html);
            Assert.DoesNotContain("id=\"search-", html);
        }
    }

    [DbFact]
    public async Task Wildcards_are_plain_text()
    {
        var html = await Html("/en/search?q=" + Uri.EscapeDataString("%_"));
        Assert.Contains("Nothing found for", html);
    }

    [DbFact]
    public async Task One_letter_asks_for_more()
    {
        var html = await Html("/en/search?q=k");
        Assert.Contains("Type at least 2 letters.", html);
        Assert.DoesNotContain("Nothing found for", html);
    }

    [DbFact]
    public async Task Untidy_queries_and_legacy_links_redirect()
    {
        var r = await _client.GetAsync("/en/search?q=%20%20dug%20%20%20g%20");
        Assert.Equal(HttpStatusCode.MovedPermanently, r.StatusCode);
        Assert.Equal("/en/search?q=dug%20g", r.Location());

        r = await _client.GetAsync("/search?q=dug");
        Assert.Equal(HttpStatusCode.Found, r.StatusCode);
        Assert.Equal("/en/search?q=dug", r.Location());
    }

    [DbFact]
    public async Task The_empty_search_page_offers_topics_cultures_and_coming_events()
    {
        var html = await Html("/en/search");
        Assert.Contains("Not sure what to search for?", html);
        Assert.Contains("href=\"/en/news/category/3\"", html);
        Assert.Contains("href=\"/1/en\"", html);
        Assert.Contains("/en/events/70/kilti-lakay-show", html);
        Assert.Contains("data-suggest-start=\"false\"", html); // it is all on the page already
        Assert.Contains("data-suggest-start=\"true\"", await Html("/en/search?q=dug"));
    }

    [DbFact]
    public async Task The_empty_box_suggests_topics_and_coming_events()
    {
        var html = await Html("/en/search/suggest?in=news");
        Assert.DoesNotContain("<html", html);
        Assert.Contains("Popular topics", html);
        Assert.Contains("href=\"/en/news/category/3\"", html);
        Assert.Contains("href=\"/1/en/news\"", html);
        Assert.Contains("Coming events", html);
        Assert.Contains("/en/events/70/kilti-lakay-show", html);
        Assert.DoesNotContain("data-all", html);
        // Inside a culture: only its own.
        html = await Html("/en/search/suggest?in=news&site=5");
        Assert.DoesNotContain("suggest-cultures", html);
        Assert.DoesNotContain("Kilti Lakay", html);
        Assert.Contains("href=\"/5/en/news/category/3\"", html);
    }

    [DbFact]
    public async Task Suggestions_find_the_start_of_a_word_other_spellings_and_cultures()
    {
        var html = await Html("/en/search/suggest?q=mak");
        Assert.Contains("/en/news/1538/", html);
        Assert.Contains("href=\"/en/search?q=mak\"", html);
        Assert.DoesNotContain("closest", html);
        // The culture's name and a word of the title together.
        Assert.Contains("/en/news/1538/", await Html("/en/search/suggest?q=haiti%20leaves"));
        // Slips of the finger.
        html = await Html("/en/search/suggest?q=makya");
        Assert.Contains("closest", html);
        Assert.Contains("/en/news/1538/", html);
        Assert.Contains("href=\"/1/en\"", await Html("/en/search/suggest?q=hat"));
        // Artists too, but only in the site's box.
        Assert.Contains("/en/artists/5/dug-g", await Html("/en/search/suggest?q=dug"));
        Assert.DoesNotContain("/artists/", await Html("/en/search/suggest?in=news&q=dug"));
        Assert.DoesNotContain("/news/", await Html("/en/search/suggest?in=events&q=leaves"));
        Assert.DoesNotContain("/en/news/", await Html("/en/search/suggest?in=events&q=mak"));
        // Nothing hidden, and one letter finds too much.
        foreach (var q in new[] { "draft", "deleted" })
            Assert.DoesNotContain("role=\"option\"", await Html("/en/search/suggest?q=" + q));
        Assert.Equal("", await Html("/en/search/suggest?q=m"));
    }

    [DbFact]
    public async Task Results_forgive_accents_word_order_and_spelling()
    {
        var html = await Html("/en/search?q=vertieres");
        Assert.Contains("Battle of Verti", html);
        Assert.DoesNotContain("closest", html);
        Assert.Contains("/en/news/1538/", await Html("/en/search?q=leaves%20haiti"));
        html = await Html("/en/search?q=makya");
        Assert.Contains("closest", html);
        Assert.Contains("/en/news/1538/", html);
        Assert.Contains("/en/artists/6/dixie-band", await Html("/en/search?q=dixy"));
    }
}
