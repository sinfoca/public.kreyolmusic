using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class MusicPageTests : IAsyncLifetime
{
    private const string Canonical = "<link rel=\"canonical\" href=\"http://localhost:5162";
    private const string Vol2 = "/en/music/releases/127/kreyol-music-25th-year-vol-2";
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

    private async Task AssertRedirect(string from, string to, HttpStatusCode code = HttpStatusCode.MovedPermanently)
    {
        var r = await _client.GetAsync(from);
        Assert.Equal(code, r.StatusCode);
        Assert.Equal(to, r.Location());
    }

    [DbFact]
    public async Task Music_home_shows_featured_labels_and_latest()
    {
        var html = await Html("/en/music");
        Assert.Contains("<title>Music | Kreyol Music</title>", html);
        // Featured: only releases whose window includes today (2026-12-21); 100's window ended in 2019.
        var featured = html[html.IndexOf("Now featuring", StringComparison.Ordinal)..html.IndexOf(">Labels<", StringComparison.Ordinal)];
        Assert.Contains(Vol2, featured);
        Assert.DoesNotContain("/releases/100/", featured);
        // Labels with releases only; inactive and empty labels are hidden.
        Assert.Contains("href=\"/en/music/labels/1/kreyol-music\"", html);
        Assert.DoesNotContain("Melodie Makers", html);
        Assert.DoesNotContain("Closed Label", html);
        Assert.DoesNotContain("Pending release", html);
        Assert.DoesNotContain("closed label", html);
        // Year 7 is not shown as a date.
        Assert.Contains("Koudjay Tribute", html);
        Assert.DoesNotContain(">7<", html);
        Assert.Contains("href=\"/en/music\" aria-current=\"page\">All music</a>", html);
    }

    [DbFact]
    public async Task Label_page_lists_its_releases()
    {
        var html = await Html("/fr/music/labels/1/kreyol-music");
        Assert.Contains("<title>Kreyol Music | Kreyol Music</title>", html);
        Assert.Contains("Established in Florida since 1999.", html);
        Assert.Contains("Certificate Of Appreciation 2014 <br /> Miami-Dade County", html);
        Assert.Contains("3 sorties", html);
        Assert.Contains("/fr/music/releases/127/kreyol-music-25th-year-vol-2", html);
        Assert.Contains(Canonical + "/fr/music/labels/1/kreyol-music\"", html);
    }

    [DbFact]
    public async Task Release_page_lists_numbered_tracks_with_credits()
    {
        var html = await Html(Vol2);
        Assert.Contains("<title>Kreyol Music 25th Year Vol 2 | Kreyol Music</title>", html);
        Assert.Contains("href=\"/en/music/labels/1/kreyol-music\"", html);
        Assert.Contains("2 tracks", html);
        Assert.True(html.IndexOf("FLANM / Dug G", StringComparison.Ordinal) < html.IndexOf("<strong>POU 2022</strong>", StringComparison.Ordinal));
        Assert.Contains("3:55", html);
        Assert.Contains("1:02:07", html);
        // Credits link public artists only (8 is hidden).
        Assert.Contains("href=\"/en/artists/5/dug-g\">DUG G</a>", html);
        Assert.Contains("href=\"/en/artists/6/dixie-band\">DIXIE BAND</a>", html);
        Assert.DoesNotContain("Hidden Artist", html);
        Assert.Contains("href=\"" + Vol2 + "?track=1#player\"", html);
        Assert.Contains("href=\"https://youtube.com/playlist?list=OLAK5uy_abc\"", html);
        Assert.Contains("KMCD-77432", html);
        Assert.DoesNotContain("<iframe", html); // nothing plays until asked
        Assert.Contains("\"@type\":\"MusicAlbum\"", html);
        Assert.Contains("\"duration\":\"PT3M55S\"", html);
        Assert.Contains(Canonical + Vol2 + "\"", html);
    }

    [DbFact]
    public async Task Track_link_opens_the_release_and_plays_that_track()
    {
        var html = await Html(Vol2 + "?track=2");
        Assert.Contains("<title>POU 2022 · Kreyol Music 25th Year Vol 2 | Kreyol Music</title>", html);
        Assert.Contains("https://www.youtube-nocookie.com/embed/89ArHGMqHS0?autoplay=1", html);
        Assert.Contains("<li aria-current=\"true\">", html);
        Assert.Contains(Canonical + Vol2 + "\"", html); // one canonical for every track

        // A release whose tracks aren't on YouTube says so instead of showing a dead player.
        html = await Html("/en/music/releases/100/pou-2022?track=2");
        Assert.Contains("be played here yet.", html);
        Assert.Contains("Coming soon", html);
    }

    [DbTheory]
    [InlineData("/en/music/releases/90/pending-release")]
    [InlineData("/en/music/releases/200/release-on-a-closed-label")]
    [InlineData("/en/music/releases/999/x")]
    [InlineData("/en/music/labels/9/closed-label")]
    [InlineData("/en/music/labels/77/x")]
    [InlineData("/music?release=90")]
    public async Task Hidden_or_unknown_is_404(string url) =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(url)).StatusCode);

    [DbFact]
    public async Task Old_links_and_bad_tracks_redirect()
    {
        await AssertRedirect("/en/music/releases/127", Vol2);
        await AssertRedirect("/en/music/releases/127/old-slug?track=2", Vol2 + "?track=2");
        await AssertRedirect(Vol2 + "?track=9", Vol2);
        await AssertRedirect(Vol2 + "?track=x", Vol2);
        await AssertRedirect("/en/music/labels/1", "/en/music/labels/1/kreyol-music");
        // The old site's links have no language and use track ids.
        await AssertRedirect("/music?label=1&release=127&track=1161", Vol2 + "?track=2", HttpStatusCode.Found);
        await AssertRedirect("/music?label=1", "/en/music/labels/1/kreyol-music", HttpStatusCode.Found);
        await AssertRedirect("/music", "/en/music", HttpStatusCode.Found);
        await AssertRedirect("/fr/music?release=127", "/fr/music/releases/127/kreyol-music-25th-year-vol-2");
    }

    [DbFact]
    public async Task Artist_songs_link_to_the_track_on_its_release()
    {
        var html = await Html("/en/artists/5/dug-g");
        Assert.Contains("href=\"" + Vol2 + "?track=2#player\">POU 2022</a>", html);
        Assert.Contains("href=\"/en/music/releases/100/pou-2022?track=1#player\">POU 2022</a>", html);
    }

    [DbFact]
    public async Task The_music_search_finds_songs_by_title_or_artist_and_links_to_play_them()
    {
        var html = await Html("/en/music");
        Assert.Contains("class=\"music-search\"", html);
        Assert.Contains("placeholder=\"Search songs, albums and artists\"", html);

        // By song title: the song, its album, and a link that opens the album on that track.
        html = await Html("/en/music?q=flanm");
        Assert.Contains("Results for “flanm”", html.Replace("&#x201C;", "“").Replace("&#x201D;", "”"));
        Assert.Contains("<strong>FLANM / Dug G</strong>", html);
        Assert.Contains($"href=\"{Vol2}?track=1#player\"", html);
        Assert.Contains("on Kreyol Music 25th Year Vol 2", html);
        Assert.Contains("<meta name=\"robots\" content=\"noindex", html);
        Assert.DoesNotContain(">Latest releases</h2>", html);

        // By artist: every public song they are credited on; hidden and removed songs stay out.
        html = await Html("/en/music?q=dug%20g");
        Assert.Contains("<strong>POU 2022</strong>", html);
        Assert.Contains("<strong>2 LAWON</strong>", html);
        Assert.DoesNotContain("Unreleased song", html);
        Assert.DoesNotContain("Removed song", html);

        // Albums match too; nothing found says so.
        Assert.Contains(">Albums <span class=\"count\">", await Html("/en/music?q=25th"));
        Assert.Contains("Nothing found for", await Html("/en/music?q=zzzzzz"));
        // One letter is not a search.
        Assert.Contains(">Latest releases</h2>", await Html("/en/music?q=a"));
    }

    [DbFact]
    public async Task A_label_page_searches_only_that_label()
    {
        var html = await Html("/en/music/labels/1/kreyol-music?q=lawon");
        Assert.Contains("<strong>2 LAWON</strong>", html);
        Assert.Contains("action=\"/en/music/labels/1/kreyol-music\"", html);
        var other = await _client.GetAsync("/en/music/labels/2?q=lawon");
        if (other.StatusCode == HttpStatusCode.MovedPermanently)
            Assert.EndsWith("?q=lawon", other.Headers.Location!.OriginalString);
    }

    [DbFact]
    public async Task Suggestions_while_typing_list_artists_songs_and_albums()
    {
        var html = await Html("/en/music/suggest?q=dug");
        Assert.DoesNotContain("<html", html);
        Assert.Contains("href=\"/en/artists/5/dug-g\"", html);
        Assert.Contains($"href=\"{Vol2}?track=1#player\"", html);
        Assert.Contains("href=\"/en/music?q=dug\"", html);
        Assert.DoesNotContain("closest", html);
        Assert.Contains("<strong>Kreyol Music 25th Year Vol 2</strong>", await Html("/en/music/suggest?q=25th"));
        // Another spelling; an artist without songs; nothing hidden.
        html = await Html("/en/music/suggest?q=dixy");
        Assert.Contains("closest", html);
        Assert.Contains("/en/artists/6/dixie-band", html);
        Assert.Contains("/en/artists/7/woklo", await Html("/en/music/suggest?q=wok"));
        Assert.DoesNotContain("role=\"option\"", await Html("/en/music/suggest?q=unreleased"));
        // A label's box stays with its own songs, and one letter finds too much.
        Assert.DoesNotContain("/artists/", await Html("/en/music/suggest?label=1&q=dug"));
        Assert.DoesNotContain("role=\"option\"", await Html("/en/music/suggest?label=3&q=dug"));
        Assert.Equal("", await Html("/en/music/suggest?q=d"));
    }

    [DbFact]
    public async Task Newcomers_get_songs_and_artists_to_start_from()
    {
        var html = await Html("/en/music");
        Assert.Contains("Songs to try", html);
        Assert.Contains("data-video=\"nwZRQkga9vE\"", html);
        Assert.Contains("href=\"/en/music?mix=1#try\"", html);
        Assert.Contains("data-suggest=\"/en/music/suggest\"", html);
        await Html("/en/music?mix=99999999999");

        html = await Html("/en/artists");
        Assert.Contains("Artists to discover", html);
        Assert.Contains("class=\"listen\"", html);
        Assert.Contains("data-suggest=\"/en/music/suggest\"", html);
        Assert.DoesNotContain("Artists to discover", await Html("/en/artists?q=dug"));
    }

    [DbFact]
    public async Task Searches_that_find_nothing_as_typed_show_the_closest()
    {
        var html = await Html("/en/music?q=flamn");
        Assert.Contains("closest", html);
        Assert.Contains("<strong>FLANM / Dug G</strong>", html);
        html = await Html("/en/artists?q=dixy");
        Assert.Contains("closest", html);
        Assert.Contains("/en/artists/6/dixie-band", html);
    }
}
