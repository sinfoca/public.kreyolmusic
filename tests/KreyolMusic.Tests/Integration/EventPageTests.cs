using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class EventPageTests : IAsyncLifetime
{
    private const string Kilti = "/en/events/70/kilti-lakay-show";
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

    private static int At(string html, string text)
    {
        var i = html.IndexOf(text, StringComparison.Ordinal);
        Assert.True(i >= 0, $"'{text}' not found");
        return i;
    }

    [DbFact]
    public async Task Events_page_groups_upcoming_history_and_past()
    {
        var html = await Html("/en/events");
        // Upcoming (ongoing first), then this season in history, then recent, then more history.
        Assert.True(At(html, "Upcoming and happening now") < At(html, "Makaya season"));
        Assert.True(At(html, "Makaya season") < At(html, "Kilti Lakay Show"));
        Assert.True(At(html, "Coming up in history") < At(html, "Military Academy"));
        Assert.Contains("Anniversary on 22 December", html);
        Assert.True(At(html, "Recent events") < At(html, "/en/events/65/kilti-lakay-show"));
        Assert.True(At(html, "More from history") < At(html, "Battle of Vertières"));
        Assert.DoesNotContain("Creole Heritage Month", html); // review pending
        Assert.DoesNotContain("Deleted show", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162/en/events\"", html);
        Assert.Contains("hreflang=\"fr\" href=\"http://localhost:5162/fr/events\"", html);
    }

    [DbFact]
    public async Task Culture_events_only_show_that_culture()
    {
        var html = await Html("/1/en/events");
        Assert.Contains("Haiti — events", html);
        Assert.Contains("Kilti Lakay Show", html);
        Assert.Contains("Military Academy", html);
        Assert.DoesNotContain("Makaya season", html);
        Assert.DoesNotContain("Battle of Vertières", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162/1/en/events\"", html);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/99/en/events")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/12/en/events")).StatusCode);
    }

    [DbFact]
    public async Task Short_and_legacy_event_links_redirect_to_the_canonical_one()
    {
        foreach (var url in new[] { "/en/events/70", "/en/events/70/old-title", "/events/70" })
        {
            var r = await _client.GetAsync(url);
            Assert.Equal(HttpStatusCode.MovedPermanently, r.StatusCode);
            Assert.Equal(Kilti, r.Location());
        }
        var fr = await _client.GetAsync("/fr/events/70");
        Assert.Equal("/fr/events/70/emission-kilti-lakay", fr.Location());
    }

    [DbFact]
    public async Task Event_page_has_details_action_and_social_preview()
    {
        var html = await Html(Kilti);
        Assert.Contains("<h1>Kilti Lakay Show</h1>", html);
        Assert.Contains("28 December 2026", html);
        Assert.Contains("href=\"https://liveonlineradio.net/radio-kajou\" rel=\"noopener noreferrer\" target=\"_blank\">LISTEN</a>", html);
        Assert.Contains("href=\"https://instagram.com/kreyolmusic\"", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.Contains("property=\"og:image\" content=\"https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/events/kilti.jpg\"", html);
        Assert.Contains("name=\"description\" content=\"Guest: Jimmy Moise, curator.\"", html);
        Assert.Contains("hreflang=\"fr\" href=\"http://localhost:5162/fr/events/70/emission-kilti-lakay\"", html);
        Assert.DoesNotContain("hreflang=\"crs\"", html);
        Assert.Contains("Sign in to comment and react", html);

        var fr = await Html("/fr/events/70/emission-kilti-lakay");
        Assert.Contains("Émission Kilti Lakay", fr);
        Assert.Contains(">ÉCOUTER</a>", fr);
    }

    [DbFact]
    public async Task Missing_translation_shows_original_and_points_canonical_to_it()
    {
        var html = await Html("/es/events/57/battle-of-vertieres");
        Assert.Contains("aún no está disponible", html); // the es UI text now has its own translation
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162/en/events/57/battle-of-vertieres\"", html);
    }

    [DbFact]
    public async Task Event_html_is_sanitized_and_summary_kept()
    {
        var html = await Html("/en/events/69/makaya-season");
        Assert.DoesNotContain("<script>x()", html);
        Assert.Contains("Makaya is the celebration of leaves.", html);
        Assert.Contains("Makaya holds a meaningful place", html);
    }

    [DbFact]
    public async Task Unpublished_events_are_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/events/3/creole-heritage-month")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/events/6/deleted-show")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/en/events/12345")).StatusCode);
    }

    [DbFact]
    public async Task Fans_can_comment_on_events_with_the_same_approval_rule()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        var r = await fan.SubmitFormAsync(Kilti, new() { ["body"] = "Can't wait!", ["returnUrl"] = Kilti },
            "/en/social/event/70/comment");
        Assert.Equal(Kilti + "#comment-1", r.Location());
        Assert.DoesNotContain("wait!", await Html(Kilti));
        await Fans.ExecAsync("update fans.comment set status = 'active'");
        Assert.Contains("wait!", await Html(Kilti));

        r = await fan.SubmitFormAsync(Kilti, new() { ["body"] = "x" }, "/en/social/event/3/comment");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [DbFact]
    public async Task Filters_and_search_show_one_list_that_is_not_indexed()
    {
        async Task<string> Page(string url) => await (await _client.GetAsync(url)).Content.ReadAsStringAsync();
        var html = await Page("/en/events");
        Assert.Contains("href=\"/en/events?when=week\"", html);
        Assert.Contains("href=\"/en/events?kind=show\"", html);
        Assert.Contains("href=\"/1/en/events\"", html);
        Assert.DoesNotContain("content=\"noindex\"", html);

        html = await Page("/en/events?kind=show");
        Assert.Contains("/en/events/70/", html);
        Assert.Contains("/en/events/65/", html);
        Assert.DoesNotContain("/en/events/53/", html);
        Assert.Contains("content=\"noindex\"", html);
        Assert.Contains("href=\"/en/events?kind=show&amp;when=past\"", html);

        html = await Page("/en/events?kind=show&when=past");
        Assert.DoesNotContain("/en/events/70/", html);
        Assert.Contains("/en/events/65/", html);

        html = await Page("/en/events?q=vertieres");
        Assert.Contains("/en/events/57/", html);
        Assert.DoesNotContain("/en/events/70/", html);
        Assert.Contains("closest", await Page("/en/events?q=vertiers"));
        // Unknown filters are ignored.
        Assert.DoesNotContain("content=\"noindex\"", await Page("/en/events?kind=x&when=y"));
    }
}
