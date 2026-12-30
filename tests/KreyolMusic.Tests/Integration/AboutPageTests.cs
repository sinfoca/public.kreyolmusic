using System.Net;
using System.Text.RegularExpressions;
using KreyolMusic.Web.Infrastructure;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

public sealed class AboutPageTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        // The live-productions archive (subcategory 31) and a second team member, for this class only.
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            insert into public.tarticlesubcategory values (31, 3, 'Archive', 'ac');
            insert into public.tnews values
              (1199, 1, 'published', 'i', 'kreyolmusic/img/archive-2026-01-yainer-studio-2014.jpg', null, 'published', 31, '2026-12-15 09:14:50+00'),
              (1200, 1, 'published', 'i', 'kreyolmusic/img/archive-2026-02-big-wall-studios.jpg', null, 'published', 31, '2026-12-15 09:14:50+00'),
              (1201, 1, 'published', null, null, null, 'published', 31, '2026-12-15 09:14:50+00'),
              (1202, 1, 'pending', 'i', 'kreyolmusic/img/draft.jpg', null, 'pending', 31, '2026-12-15 09:14:50+00');
            insert into public.tnews_localized (news_id, nl_lang, nl_title, is_original_text) values
              (1199, 'en', 'Yainer Studio 2014', true), (1200, 'en', 'Big Wall Studios', true),
              (1201, 'en', 'No photo', true), (1202, 'en', 'Not approved', true);
            insert into public.tartistrole (ar_id, ar_status, ar_key, ar_is_staff, ar_title, ar_order) values
              (18, 'active', 'communitymanager', true, 'Community Manager', 4);
            insert into public.tartistrole_localized (arl_lang, arl_title, ar_id) values
              ('fr', 'Fondateur et Président', 14), ('fr', 'Gestionnaire de communauté', 18);
            insert into public.tartist (artist_id, site_id, artist_name, artist_status, artist_collaborating) values
              (1, 0, 'Serge Morisseau (SÈGO)', 'ac', true);
            insert into public.tartistrolelink (artist_id, ar_id, arlink_status, arlink_is_primary) values (1, 18, 'active', true);
            """, conn);
        await cmd.ExecuteNonQueryAsync();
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
    public async Task About_page_has_mission_team_labels_and_contacts()
    {
        var html = await Html("/en/about");
        Assert.Contains("<title>About us | Kreyol Music</title>", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162/en/about\" />", html);
        Assert.Contains("<link rel=\"alternate\" hreflang=\"fr\" href=\"http://localhost:5162/fr/about\" />", html);
        Assert.Contains("The leading Creole culture platform", html);
        // The team comes from the staff roles.
        Assert.Contains("<strong>Serge Morisseau (SÈGO)</strong>", html);
        // The founder has a section of their own and isn't repeated in the team.
        Assert.Contains("<p class=\"eyebrow\">Founder &amp; President</p>", html);
        Assert.Contains("<h2>Jeff Wainwright</h2>", html);
        Assert.DoesNotContain("JEFF WAINWRIGHT", html);
        // Labels link to their pages.
        Assert.Contains("href=\"/en/music/labels/1/kreyol-music\"", html);
        Assert.Contains("Founded 1999", html);
        Assert.Contains("1988 – 2010", html);
        Assert.Contains("href=\"mailto:administration@kreyolmusic.com\"", html);
        Assert.Contains("<a href=\"/en/about\" aria-current=\"page\">About us</a>", html); // main menu
        Assert.Contains("<a href=\"/en/about\">About us</a>", html); // footer
    }

    [DbFact]
    public async Task Main_menu_groups_music_links_and_keeps_businesses_and_store_visible()
    {
        var html = await _client.GetStringAsync("/en/about");
        var nav = html[html.IndexOf("<nav id=\"main-nav\"")..];
        nav = nav[..nav.IndexOf("</nav>")];
        string Group(string label) => nav[nav.IndexOf($"<summary>{label}</summary>")..].Split("</details>")[0];

        foreach (var path in new[] { "music", "artists", "playlists", "shows" })
            Assert.Contains($"href=\"/en/{path}\"", Group("Music"));
        // Businesses and Store are links of their own, never inside a dropdown.
        var visible = System.Text.RegularExpressions.Regex.Replace(nav, "<details.*?</details>", "",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.Contains("<a href=\"/en/marketplace\">Businesses</a>", visible);
        Assert.Contains("<a href=\"/en/store\">Store</a>", visible);
        Assert.Contains("class=\"nav-radio\" href=\"/en/radio\"", nav);
    }

    [DbFact]
    public async Task Produced_artists_link_only_to_public_profiles()
    {
        var html = await Html("/en/about");
        Assert.Contains("<a href=\"/en/artists/5/dug-g\">Dug G</a>", html);
        Assert.Contains("<li>Skandal</li>", html); // artist 30 has no public profile here
        Assert.Contains("<li>Jimmy Cliff</li>", html);
    }

    [DbFact]
    public async Task Timeline_groups_past_shows_by_year_with_labels_and_awards()
    {
        Assert.Equal(65, AboutShows.All.Count);
        var html = WebUtility.HtmlDecode(await Html("/en/about"));
        Assert.Equal(1, Regex.Count(html, "<span class=\"ab-num\">2001</span>"));
        Assert.Contains("<b>Founds Melodie Makers</b>", html);
        Assert.Contains("<b>Maracas d’Or in Paris, for the Skandal album</b>", html);
        Assert.Contains("15 shows", html); // 2001
        Assert.Contains("1 show<", html);  // 1992
        Assert.Contains("24 December · Dance night · Djumbala Night Club, Port-au-Prince, Haiti", html);
        Assert.DoesNotContain("about.", html.Replace("/about", "")); // every label has a text
    }

    [DbTheory, InlineData("ht"), InlineData("es"), InlineData("pt"), InlineData("zh"), InlineData("ja")]
    public async Task Every_language_has_its_own_text(string lang)
    {
        var html = WebUtility.HtmlDecode(await Html($"/{lang}/about"));
        Assert.DoesNotContain("about.kind", html);
        Assert.DoesNotContain("has spent more than thirty years", html);
        Assert.DoesNotContain("Dance night", html);
        if (lang == "ht") Assert.Contains("24 desanm · Sware dansan", html);
    }

    [DbFact]
    public async Task Archive_photos_come_from_subcategory_31()
    {
        var html = await Html("/en/about");
        Assert.Contains("id=\"live-productions\"", html);
        Assert.Contains("href=\"/en/news/1199/yainer-studio-2014\"", html);
        Assert.Contains("alt=\"Yainer Studio 2014\"", html);
        Assert.Contains("archive-2026-02-big-wall-studios.jpg", html);
        Assert.True(html.IndexOf("/en/news/1199/", StringComparison.Ordinal) < html.IndexOf("/en/news/1200/", StringComparison.Ordinal));
        Assert.DoesNotContain("No photo", html);
        Assert.DoesNotContain("Not approved", html);
        Assert.DoesNotContain("class=\"more-photos\"", html); // 2 photos fit in the preview
    }

    [DbFact]
    public async Task Page_is_translated()
    {
        var html = await Html("/fr/about");
        Assert.Contains("La plateforme de référence de la culture créole", html);
        Assert.Contains("<p class=\"eyebrow\">Fondateur et Président</p>", html);
        Assert.Contains("Fondé en 1999", html);
        Assert.Contains("href=\"/fr/news/1199/yainer-studio-2014\"", html);
    }

    [DbFact]
    public async Task Old_links_redirect_to_the_visitor_language()
    {
        foreach (var from in new[] { "/connect", "/about" })
        {
            var r = await _client.GetAsync(from);
            Assert.Equal(HttpStatusCode.Found, r.StatusCode);
            Assert.Equal("/en/about", r.Location());
        }
    }
}
