using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class ArtistPageTests : IAsyncLifetime
{
    private const string Canonical = "<link rel=\"canonical\" href=\"http://localhost:5162";
    private const string DugG = "/en/artists/5/dug-g";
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
    public async Task The_music_page_links_to_the_pages_under_it()
    {
        var html = await _client.GetStringAsync("/en/music");
        var links = html[html.IndexOf("<nav class=\"music-sections\"")..].Split("</nav>")[0];
        foreach (var path in new[] { "artists", "playlists", "shows" })
            Assert.Contains($"<a href=\"/en/{path}\">", links);
    }

    [DbTheory]
    [InlineData("/en/artists", null)]
    [InlineData("/1/en/artists", "/en/artists")]
    [InlineData("/en/artists/5/dug-g", "/en/artists")]
    [InlineData("/en/playlists", null)]
    [InlineData("/en/shows", null)]
    [InlineData("/1/en/shows", "/en/shows")]
    public async Task Pages_in_the_music_menu_link_back_to_music(string path, string? parent)
    {
        var html = await _client.GetStringAsync(path);
        var crumbs = html[html.IndexOf("<nav class=\"crumbs\"")..].Split("</nav>")[0];
        Assert.Contains("<a href=\"/en/music\">Music</a>", crumbs);
        if (parent is not null) Assert.Contains($"<a href=\"{parent}\">", crumbs);
        Assert.Contains("<span aria-current=\"page\">", crumbs);
    }

    [DbFact]
    public async Task Directory_lists_only_public_artists()
    {
        var html = await Html("/en/artists");
        Assert.Contains("<title>Artists | Kreyol Music</title>", html);
        Assert.Contains("3 artists", html);
        Assert.Contains("href=\"/en/artists/5/dug-g\"", html);
        Assert.Contains("DIXIE BAND", html);
        Assert.Contains("Woklo", html);
        Assert.DoesNotContain("Hidden Artist", html);   // not collaborating
        Assert.DoesNotContain("JEFF WAINWRIGHT", html); // staff
        Assert.DoesNotContain("Inactive Artist", html);
        // Initials stand in for a missing photo; artists with no role say "Artist".
        Assert.Contains("<span class=\"initials\" aria-hidden=\"true\">WO</span>", html);
        Assert.Contains("<span class=\"role\">Artist</span>", html);
        // Type chips: only roles with public artists, never staff or empty ones.
        Assert.Contains("href=\"/en/artists/type/1\"", html);
        Assert.Contains("href=\"/en/artists/type/5\"", html);
        Assert.DoesNotContain("/en/artists/type/6", html);
        Assert.DoesNotContain("/en/artists/type/14", html);
        Assert.Contains(Canonical + "/en/artists\"", html);
        Assert.Contains("hreflang=\"fr\" href=\"http://localhost:5162/fr/artists\"", html);
    }

    [DbFact]
    public async Task Culture_and_type_lists()
    {
        var html = await Html("/1/fr/artists/type/5");
        Assert.Contains("<title>Haiti · Groupe musical | Kreyol Music</title>", html);
        Assert.Contains("DIXIE BAND", html);
        Assert.DoesNotContain("DUG G", html);
        Assert.Contains(Canonical + "/1/fr/artists/type/5\"", html);

        html = await Html("/5/en/artists");
        Assert.Contains("Woklo", html);
        Assert.DoesNotContain("DIXIE BAND", html);

        html = await Html("/en/artists?q=dug");
        Assert.Contains("DUG G", html);
        Assert.DoesNotContain("Woklo", html);
        Assert.Contains("noindex", html);
    }

    [DbTheory]
    [InlineData("/en/artists/type/14")]   // staff role
    [InlineData("/en/artists/type/6")]    // nobody has it
    [InlineData("/12/en/artists")]
    [InlineData("/en/artists?page=5")]
    [InlineData("/en/artists/8/hidden-artist")]
    [InlineData("/en/artists/3/jeff-wainwright")]
    [InlineData("/en/artists/9/inactive-artist")]
    [InlineData("/en/artists/999/nobody")]
    public async Task Unknown_or_hidden_is_404(string url)
    {
        var r = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [DbFact]
    public async Task Old_and_query_links_redirect_to_one_address()
    {
        await AssertRedirect("/artists/5", DugG);
        await AssertRedirect("/en/artists/5", DugG);
        await AssertRedirect("/en/artists/5/wrong-slug", DugG);
        await AssertRedirect("/en/artists?type=band&site=1", "/1/en/artists/type/5");
        await AssertRedirect("/fr/artists?type=5&q=dix", "/fr/artists/type/5?q=dix");
        await AssertRedirect("/en/artists?page=1", "/en/artists");
        // No language in the old link: the visitor's language decides, so not permanent.
        await AssertRedirect("/artists?site=1", "/1/en/artists", HttpStatusCode.Found);
    }

    [DbFact]
    public async Task Profile_shows_bio_links_and_songs_once()
    {
        var html = await Html(DugG);
        Assert.Contains("<title>DUG G | Kreyol Music</title>", html);
        Assert.Contains("<h1>DUG G</h1>", html);
        Assert.Contains("<span class=\"tag\">Singer</span>", html);
        Assert.Contains("href=\"/1/en\"", html);   // culture
        // Bio: &nbsp; between words becomes normal spaces so text wraps on words.
        Assert.Contains("DUG G was born in Port-de-Paix.", html);
        Assert.DoesNotContain("&nbsp;", html);
        // Links: only real pages on the right platform.
        Assert.Contains("href=\"https://www.instagram.com/dugg\"", html);
        Assert.DoesNotContain(">Spotify<", html);
        // The footer links to Kreyol Music's own YouTube, so look only at the artist's part of the page.
        Assert.DoesNotContain(">YouTube<", html[..html.IndexOf("<footer class=\"site-footer\"", StringComparison.Ordinal)]);
        Assert.Contains(">Website<", html);
        // Discography: songs grouped by album (cover, year, label), newest album first.
        Assert.Contains("Discography <span class=\"count\">2 albums · 3 songs</span>", html);
        Assert.True(html.IndexOf(">2024</h3>", StringComparison.Ordinal) < html.IndexOf(">2022</h3>", StringComparison.Ordinal));
        Assert.Contains("covers/127.jpg", html);
        Assert.Contains("<a href=\"/en/music/labels/1/kreyol-music\">Kreyol Music</a>", html);
        // "POU 2022" is on both albums, so it appears under each, linking to its own track.
        Assert.Contains("<li value=\"2\"><a href=\"/en/music/releases/127/kreyol-music-25th-year-vol-2?track=2#player\">POU 2022</a></li>", html);
        Assert.Contains("<li value=\"1\"><a href=\"/en/music/releases/100/pou-2022?track=1#player\">POU 2022</a></li>", html);
        Assert.DoesNotContain("Unreleased song", html);
        Assert.DoesNotContain("Removed song", html);
        // Person JSON-LD with sameAs links.
        Assert.Contains("\"@type\":\"Person\"", html);
        Assert.Contains(Canonical + DugG + "\"", html);
        Assert.Contains("og:type\" content=\"profile\"", html);
    }

    [DbFact]
    public async Task Profile_has_facts_play_button_share_bar_and_collaborators()
    {
        var html = await Html(DugG);
        Assert.Contains("<span>2 albums · 3 songs</span>", html);
        Assert.Contains("<span>2022–2024</span>", html);
        // Play starts the newest album's first song by this artist.
        Assert.Contains("class=\"button play-latest\" href=\"/en/music/releases/127/kreyol-music-25th-year-vol-2?track=1#player\"", html);
        // Social links as brand icons.
        Assert.Contains("class=\"social-instagram\" href=\"https://www.instagram.com/dugg\"", html);
        // Share bar with the absolute address.
        Assert.Contains("https://wa.me/?text=DUG%20G%20%7C%20Kreyol%20Music%20", html);
        Assert.Contains("sharer.php?u=" + Uri.EscapeDataString("http://localhost/en/artists/5/dug-g"), html);
        Assert.Contains("og:url\" content=\"http://localhost/en/artists/5/dug-g", html);
        Assert.Contains("/js/share.js", html);
        // Collaborators: artists credited on the same tracks.
        Assert.Contains("<span class=\"collab-name\">DIXIE BAND</span>", html);
        Assert.Contains("1 song together", html);
    }

    [DbFact]
    public async Task Discography_can_be_grouped_by_label()
    {
        var html = await Html(DugG + "?by=label");
        Assert.Contains("<h3 class=\"disc-group-title\">Kreyol Music</h3>", html);
        Assert.Contains("aria-current=\"page\">By label</a>", html);
        // Same page for search engines.
        Assert.Contains(Canonical + DugG + "\"", html);
    }

    [DbFact]
    public async Task Profile_in_french_uses_the_french_bio_safely()
    {
        var html = await Html("/fr/artists/5/dug-g");
        Assert.Contains("DUG G est né à Port-de-Paix.", html);
        Assert.DoesNotContain("<script>alert", html);
        Assert.Contains("<span class=\"tag\">Chanteur</span>", html);

        // Chinese has no translation: the English original is shown with a notice.
        html = await Html("/zh/artists/5/dug-g");
        Assert.Contains("DUG G was born in Port-de-Paix.", html);
        Assert.Contains("class=\"notice\"", html);
        Assert.Contains("<span class=\"tag\">歌手</span>", html);
    }

    [DbFact]
    public async Task Band_profile_is_a_music_group_with_a_placeholder_photo()
    {
        var html = await Html("/en/artists/6/dixie-band");
        Assert.Contains("\"@type\":\"MusicGroup\"", html);
        Assert.Contains("artist-photo initials", html);
        Assert.DoesNotContain("Biography", html);

        html = await Html("/en/artists/7/woklo");
        Assert.Contains("<p>Plain text bio.</p><p>Second paragraph.</p>", html);
    }
}
