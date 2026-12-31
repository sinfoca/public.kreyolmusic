using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class NewsListTests : IAsyncLifetime
{
    private const string Canonical = "<link rel=\"canonical\" href=\"http://localhost:5162";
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

    private async Task AssertRedirect(string from, string to)
    {
        var r = await _client.GetAsync(from);
        Assert.Equal(HttpStatusCode.MovedPermanently, r.StatusCode);
        Assert.Equal(to, r.Location());
    }

    [DbFact]
    public async Task All_news_lists_every_culture_with_active_categories()
    {
        var html = await Html("/en/news");
        Assert.Contains("<title>Articles | Kreyol Music</title>", html);
        Assert.Contains("Makaya: The Sacred Power of Leaves", html);
        Assert.Contains("Gordon Henderson", html);
        Assert.Contains("Poulet aux noix de cajou", html);   // shown in its original language
        Assert.Contains("Community notice", html);           // the list itself is not limited by category
        Assert.DoesNotContain("Draft article", html);
        Assert.Contains("4 stories", html);
        // Chips: active categories that have stories here; never inactive ones.
        Assert.Contains("href=\"/en/news/category/3\"", html);
        Assert.Contains("href=\"/en/news/category/6\"", html);
        Assert.DoesNotContain("/en/news/category/2", html);
        Assert.Contains(Canonical + "/en/news\"", html);
        Assert.Contains("hreflang=\"fr\" href=\"http://localhost:5162/fr/news\"", html);
        Assert.Contains("href=\"/en/news\" aria-current=\"page\">Articles</a>", html); // main nav
    }

    [DbFact]
    public async Task Culture_news_only_shows_that_culture()
    {
        var html = await Html("/1/en/news");
        Assert.Contains("<title>Haiti · Articles | Kreyol Music</title>", html);
        Assert.Contains("Makaya: The Sacred Power of Leaves", html);
        Assert.DoesNotContain("Gordon Henderson", html);
        Assert.Contains("href=\"/1/en/news/category/3\"", html);
        Assert.Contains(Canonical + "/1/en/news\"", html);
        Assert.Contains("hreflang=\"ht\" href=\"http://localhost:5162/1/ht/news\"", html);
    }

    [DbFact]
    public async Task Category_and_subcategory_lists_use_localized_titles()
    {
        var html = await Html("/1/fr/news/category/3/subcategory/4");
        Assert.Contains("<title>Haiti · Musique et danse | Kreyol Music</title>", html);
        Assert.Contains("Makaya : Le pouvoir sacré des feuilles", html);
        Assert.DoesNotContain("Poulet", html);
        Assert.Contains("href=\"/1/fr/news/category/3\">Culture créole</a>", html); // crumb
        Assert.Contains(Canonical + "/1/fr/news/category/3/subcategory/4\"", html);

        html = await Html("/en/news/category/6");
        Assert.Contains("<title>Creole Cuisine | Kreyol Music</title>", html);
        Assert.Contains("Poulet aux noix de cajou", html);
        Assert.DoesNotContain("Makaya", html);
        Assert.DoesNotContain("Drinks", html); // inactive subcategory

        // Chinese uses the "cn" rows of the category tables.
        html = await Html("/zh/news/category/3/subcategory/4");
        Assert.Contains("<title>音乐与舞蹈 | Kreyol Music</title>", html);
        Assert.Contains("克里奥尔文化", html);
    }

    [DbFact]
    public async Task Empty_active_subcategory_is_a_page_not_a_404()
    {
        var html = await Html("/en/news/category/3/subcategory/46");
        Assert.Contains("No stories here yet.", html);
    }

    [DbTheory]
    [InlineData("/en/news/category/99")]
    [InlineData("/en/news/category/2")]                 // inactive category
    [InlineData("/en/news/category/2/subcategory/13")]  // active subcategory of an inactive category
    [InlineData("/en/news/category/6/subcategory/7")]   // inactive subcategory
    [InlineData("/en/news/category/3/subcategory/999")]
    [InlineData("/12/en/news")]                         // inactive culture
    [InlineData("/99/en/news/category/3")]
    [InlineData("/en/news?page=9")]
    public async Task Unknown_or_inactive_lists_are_404(string url)
    {
        var r = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [DbFact]
    public async Task Each_list_has_one_address()
    {
        await AssertRedirect("/en/news/category/6/subcategory/4", "/en/news/category/3/subcategory/4");
        await AssertRedirect("/1/fr/news/category/6/subcategory/4?page=2", "/1/fr/news/category/3/subcategory/4?page=2");
        await AssertRedirect("/0/en/news/category/3", "/en/news/category/3");
        await AssertRedirect("/en/news?culture=1&category=3", "/1/en/news/category/3");
        await AssertRedirect("/en/news?category=3&q=makaya", "/en/news/category/3?q=makaya");
        await AssertRedirect("/en/news?subcategory=4", "/en/news/category/0/subcategory/4");
        await AssertRedirect("/en/news/category/0/subcategory/4", "/en/news/category/3/subcategory/4");
        await AssertRedirect("/en/news?page=1", "/en/news");
        await AssertRedirect("/en/news?page=abc&q=leaves", "/en/news?q=leaves");
        await AssertRedirect("/EN/News/Category/3", "/en/news/category/3");
    }

    [DbFact]
    public async Task Long_lists_are_paged_newest_first()
    {
        await Fans.ExecAsync("""
            insert into public.tnews (news_id, site_id, news_status, review_status, article_subcategory_id, published_at)
            select 2000 + g, 5, 'published', 'published', 6, timestamptz '2025-01-01' + g * interval '1 day'
            from generate_series(1, 30) g;
            insert into public.tnews_localized (news_id, nl_lang, nl_title, is_original_text)
            select 2000 + g, 'en', 'Recipe number ' || g, true from generate_series(1, 30) g;
            """);

        var first = await Html("/en/news/category/6");
        Assert.Contains("31 stories", first);
        Assert.Contains("Page 1 of 2", first);
        Assert.Contains("Recipe number 30", first);
        Assert.DoesNotContain("Recipe number 6<", first);
        Assert.Contains("rel=\"next\" href=\"/en/news/category/6?page=2\"", first);
        Assert.DoesNotContain("rel=\"prev\"", first);
        Assert.True(first.IndexOf("Poulet", StringComparison.Ordinal) < first.IndexOf("Recipe number 30", StringComparison.Ordinal));

        var second = await Html("/en/news/category/6?page=2");
        Assert.Contains("Recipe number 1<", second);
        Assert.Contains("rel=\"prev\" href=\"/en/news/category/6\"", second);
        Assert.Contains("<title>Creole Cuisine · Page 2 of 2 | Kreyol Music</title>", second);
        Assert.Contains(Canonical + "/en/news/category/6?page=2\"", second);

        var r = await _client.GetAsync("/en/news/category/6?page=3");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [DbFact]
    public async Task Search_filters_the_list_and_is_not_indexed()
    {
        var html = await Html("/en/news?q=leaves");
        Assert.Contains("Makaya: The Sacred Power of Leaves", html);
        Assert.DoesNotContain("Gordon Henderson", html);
        Assert.Contains("1 stories", html);
        Assert.Contains("noindex", html);
        Assert.Contains(Canonical + "/en/news\"", html);

        html = await Html("/en/news?q=100%25_%5C");
        Assert.Contains("Nothing found for", html);
    }

    [DbFact]
    public async Task Article_crumbs_link_to_the_category_lists()
    {
        var html = await Html("/en/news/1538/makaya-the-sacred-power-of-leaves");
        Assert.Contains("href=\"/1/en/news/category/3\">Creole Culture</a>", html);
        Assert.Contains("href=\"/1/en/news/category/3/subcategory/4\">Music &amp; Dance</a>", html);

        // An article filed under an inactive category keeps its crumb as plain text.
        html = await Html("/en/news/1701/community-notice");
        Assert.Contains("<span>Community</span>", html);
        Assert.DoesNotContain("/news/category/2", html);
    }

    [DbFact]
    public async Task Culture_home_links_to_its_news()
    {
        var html = await Html("/1/en");
        Assert.Contains("href=\"/1/en/news\"", html);
    }

    [DbFact]
    public async Task Cultures_with_stories_are_one_tap_away()
    {
        var html = await Html("/en/news");
        Assert.Contains("href=\"/1/en/news\"", html);
        Assert.Contains("href=\"/5/en/news\"", html);
        Assert.DoesNotContain("href=\"/16/en/news\"", html); // no stories
        // The category stays, where the culture has any.
        html = await Html("/en/news/category/6");
        Assert.Contains("href=\"/1/en/news/category/6\"", html);
        Assert.DoesNotContain("href=\"/5/en/news/category/6\"", html);
        Assert.Contains("data-suggest=\"/en/search/suggest?in=news\"", html);
    }

    [DbFact]
    public async Task A_search_that_finds_nothing_as_typed_shows_the_closest_or_a_way_on()
    {
        var html = await Html("/en/news?q=makya");
        Assert.Contains("closest", html);
        Assert.Contains("/en/news/1538/", html);
        html = await Html("/5/en/news?q=makaya");
        Assert.Contains("Nothing found for", html);
        Assert.Contains("href=\"/en/news?q=makaya\"", html);
    }
}
