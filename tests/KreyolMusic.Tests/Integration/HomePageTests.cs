namespace KreyolMusic.Tests.Integration;

public sealed class HomePageTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [DbFact]
    public async Task The_home_page_is_a_dashboard_of_everything_on_the_site()
    {
        var html = await _factory.Browser().GetStringAsync("/en");
        Assert.Contains("class=\"hero-slider\"", html);
        Assert.Contains("class=\"culture-figures home-figures\"", html);
        foreach (var h in new[] { "Latest stories", "Explore the cultures", "Upcoming and happening now", "Fan playlists", "Business directory",
                     "From the community", "Be part of Kreyol Music" })
            Assert.Contains($">{h}</h2>", html);
        // Jump links match the sections.
        foreach (var id in new[] { "h-stories", "h-cultures", "h-events", "h-playlists", "h-business", "h-community" })
        {
            Assert.Contains($"href=\"#{id}\"", html);
            Assert.Contains($"id=\"{id}\"", html);
        }
        // Each culture is one click away, and the figures link to the full lists.
        Assert.Contains("href=\"/1/en\"", html);
        Assert.Contains("href=\"/5/en\"", html);
        foreach (var link in new[] { "/en/cultures", "/en/news", "/en/events", "/en/artists", "/en/shows", "/en/marketplace",
                     "/en/community", "/en/account/events/edit", "/en/account/stores/edit" })
            Assert.Contains($"href=\"{link}\"", html);
        Assert.Contains("Have an upcoming event? Add it", html);
        Assert.Contains("Join the conversation", html);
        // Nobody has an approved playlist yet: the row invites fans to make one. The menu has the list under Music.
        Assert.Contains("name your playlist and share it", html);
        Assert.Contains("href=\"/en/account/playlists/edit\"", html);
        Assert.Contains("<li><a href=\"/en/playlists\">Fan playlists</a></li>", html);
    }
}
