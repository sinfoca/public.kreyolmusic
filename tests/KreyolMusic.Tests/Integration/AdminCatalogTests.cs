using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminCatalogTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _owner = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _owner = await SignInAsync("owner@example.com", "owner-pass-1");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var c = _factory.Browser();
        var r = await c.AdminSignInAsync(_factory, new() { ["email"] = email, ["password"] = password });
        Assert.Equal("/admin", r.Location());
        return c;
    }

    private static async Task<object?> Q(string sql) => await Fans.ScalarAsync(sql);

    [DbFact]
    public async Task Artists_and_releases_are_listed_with_filters_and_dashboard_figures()
    {
        var artists = await _owner.GetStringAsync("/admin/artists");
        Assert.Contains(">DUG G</a>", artists);
        Assert.Contains("href=\"/admin/artists/5\"", artists);
        Assert.Contains("6 tracks on 3 releases", artists);
        Assert.Contains("Inactive <span>1</span>", artists);
        Assert.DoesNotContain("DIXIE BAND", await _owner.GetStringAsync("/admin/artists?q=dug"));
        Assert.Contains("DIXIE BAND", await _owner.GetStringAsync("/admin/artists?role=5"));
        var noPhoto = await _owner.GetStringAsync("/admin/artists?flag=no_photo");
        Assert.Contains("No photo", noPhoto);
        Assert.DoesNotContain(">DUG G</a>", noPhoto);

        var music = await _owner.GetStringAsync("/admin/music");
        Assert.Contains("Kreyol Music 25th Year Vol 2", music);
        Assert.Contains("Featured until 11 Feb", music);
        Assert.Contains("href=\"/admin/music/127\"", music);
        Assert.Contains("Pending release", await _owner.GetStringAsync("/admin/music?state=pending"));
        Assert.DoesNotContain("Pending release", await _owner.GetStringAsync("/admin/music?state=live"));
        Assert.Contains("POU 2022", await _owner.GetStringAsync("/admin/music?q=2+lawon")); // matches a track title
        Assert.Contains("Kreyol Music 25th Year Vol 2", await _owner.GetStringAsync("/admin/music?q=dixie")); // and a credited artist
        var featured = await _owner.GetStringAsync("/admin/music?flag=featured");
        Assert.DoesNotContain("POU 2022", featured);

        var home = await _owner.GetStringAsync("/admin/figures");
        Assert.Contains("Releases to review", home);
        Assert.Contains("<h3>Releases to complete</h3>", home);
        Assert.Contains("href=\"/admin/artists\"", home);
        Assert.Contains("href=\"/admin/music/new\"", home);
    }

    [DbFact]
    public async Task Creating_and_editing_an_artist_writes_the_current_admin_tables()
    {
        Assert.Contains("name=\"RoleId\"", await _owner.GetStringAsync("/admin/artists/new"));
        var r = await _owner.SubmitMultipartAsync("/admin/artists/new", new()
        {
            ["Name"] = "Tifane", ["SiteId"] = "5", ["RoleId"] = "1", ["Status"] = "pe", ["Language"] = "fr", ["IsSolo"] = "true",
            ["Bio"] = "<p>Chanteuse de <strong>Dominique</strong>.</p><script>x()</script>",
            ["InstagramUrl"] = "https://instagram.com/tifane", ["SpotifyUrl"] = "https://open.spotify.com/artist/1",
        }, [("Image", "tifane.png", Png)]);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var id = int.Parse(r.Location().Split('/').Last());
        Assert.Equal("5|Tifane|singer|pe|t|f|https://instagram.com/tifane|https://open.spotify.com/artist/1|" +
                     "https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/artists/test-1.png",
            await Q($"select concat_ws('|', site_id, artist_name, artist_type, artist_status, artist_is_solo, artist_collaborating, artist_instagram_url, artist_spotify_url, artist_img_url) from public.tartist where artist_id = {id}"));
        Assert.Equal("1|active|t", await Q($"select concat_ws('|', ar_id, arlink_status, arlink_is_primary) from public.tartistrolelink where artist_id = {id}"));
        Assert.Equal("fr|<p>Chanteuse de <strong>Dominique</strong>.</p>|t",
            await Q($"select concat_ws('|', al_lang, al_description, is_original_version) from public.tartist_localized where artist_id = {id}"));
        Assert.Equal("artist:" + id + " fr", await Q("select detail from fans.admin_log where action = 'artist.create'"));

        // An English biography, a new role and live: the photo stays.
        var page = await _owner.GetStringAsync($"/admin/artists/{id}?lang=en");
        Assert.Matches("Français <span class=\"state state-offline\">Original", page);
        r = await _owner.SubmitMultipartAsync($"/admin/artists/{id}?lang=en", new()
        {
            ["Name"] = "TIFANE", ["SiteId"] = "5", ["RoleId"] = "6", ["Status"] = "ac", ["Language"] = "en", ["Bio"] = "<p>Singer from Dominica.</p>",
        }, []);
        Assert.Equal($"/admin/artists/{id}?lang=en", r.Location());
        Assert.Equal("TIFANE|rapper|ac|f", await Q($"select concat_ws('|', artist_name, artist_type, artist_status, artist_img_url is null) from public.tartist where artist_id = {id}"));
        Assert.Equal("6", (await Q($"select ar_id from public.tartistrolelink where artist_id = {id}"))?.ToString());
        Assert.Equal("en,fr", await Q($"select string_agg(al_lang, ',' order by al_lang) from public.tartist_localized where artist_id = {id}"));
        Assert.Contains(">TIFANE</a>", await _owner.GetStringAsync("/admin/artists?state=live&culture=5"));
    }

    [DbFact]
    public async Task A_release_is_built_with_tracks_and_credits()
    {
        var r = await _owner.SubmitMultipartAsync("/admin/music/new", new()
        {
            ["ReleaseTitle"] = "Kompa Lakay", ["LabelId"] = "3", ["Type"] = "album", ["Date"] = "2026-12-01",
            ["Description"] = "KM-001", ["ListenUrl"] = "https://youtube.com/playlist?list=abc", ["FeatureNow"] = "true", ["intent"] = "review",
        }, [("Cover", "cover.png", Png)]);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var id = long.Parse(r.Location().Split('/').Last().Split('#')[0]);
        Assert.Equal("1|pe|album|Kompa Lakay|KM-001|2026-12-01|3|https://youtube.com/playlist?list=abc|2026-12-21|2027-03-21|" +
                     "https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/covers/test-1.png",
            await Q($"select concat_ws('|', site_id, release_status, release_type, release_title, release_desc, release_date, label_id, release_primary_url, release_featuring_start_date, release_featuring_end_date, release_cover_url) from public.trelease where release_id = {id}"));

        // Add a track, credit two artists, make one featured, then remove a credit.
        r = await _owner.SubmitFormAsync($"/admin/music/{id}", new() { ["trackTitle"] = "Lakay", ["duration"] = "3:45", ["url"] = "https://youtu.be/x", ["status"] = "ac" },
            postUrl: $"/admin/music/{id}?handler=track");
        var track = int.Parse(r.Location().Split("#track-")[1]);
        Assert.Equal($"{id}|1|Lakay|225|https://youtu.be/x|ac", await Q($"select concat_ws('|', release_id, site_id, track_title, track_duration_seconds, track_external_platform_url1, track_status) from public.ttrack where track_id = {track}"));
        foreach (var name in new[] { "dug g", "DIXIE BAND" })
            Assert.Equal(HttpStatusCode.Redirect, (await _owner.SubmitFormAsync($"/admin/music/{id}", new() { ["trackId"] = $"{track}", ["artistName"] = name, ["credit"] = "add" },
                postUrl: $"/admin/music/{id}?handler=credit")).StatusCode);
        await _owner.SubmitFormAsync($"/admin/music/{id}", new() { ["trackId"] = $"{track}", ["artistId"] = "6", ["credit"] = "featured" }, postUrl: $"/admin/music/{id}?handler=credit");
        Assert.Equal("5:false,6:true", await Q($"select string_agg(artist_id || ':' || is_featured, ',' order by artist_id) from public.ttrackartist where track_id = {track}"));
        await _owner.SubmitFormAsync($"/admin/music/{id}", new() { ["trackId"] = $"{track}", ["artistId"] = "6", ["credit"] = "remove" }, postUrl: $"/admin/music/{id}?handler=credit");
        Assert.Equal("5", (await Q($"select string_agg(artist_id::text, ',') from public.ttrackartist where track_id = {track}"))?.ToString());

        var page = await _owner.GetStringAsync($"/admin/music/{id}");
        Assert.Contains("value=\"3:45\"", page);
        Assert.Contains("href=\"/admin/artists/5\">DUG G</a>", page);
        Assert.Contains("<option value=\"DIXIE BAND\">", page);

        // An unknown artist name and a bad length are explained; nothing changes.
        var bad = await _owner.SubmitFormAsync($"/admin/music/{id}", new() { ["trackId"] = $"{track}", ["artistName"] = "Nobody", ["credit"] = "add" }, postUrl: $"/admin/music/{id}?handler=credit");
        Assert.Contains("No artist is called “Nobody”", await bad.Content.ReadAsStringAsync());
        bad = await _owner.SubmitFormAsync($"/admin/music/{id}", new() { ["trackId"] = $"{track}", ["trackTitle"] = "Lakay", ["duration"] = "3:75", ["status"] = "ac" }, postUrl: $"/admin/music/{id}?handler=track");
        Assert.Contains("minutes:seconds", await bad.Content.ReadAsStringAsync());

        // Publish, then remove the track.
        r = await _owner.SubmitMultipartAsync($"/admin/music/{id}", new() { ["ReleaseTitle"] = "Kompa Lakay", ["LabelId"] = "3", ["Type"] = "album", ["Date"] = "2026-12-01",
            ["FeaturingStart"] = "2026-12-21", ["FeaturingEnd"] = "2027-03-21", ["intent"] = "publish" }, []);
        Assert.Equal($"/admin/music/{id}", r.Location());
        Assert.Equal("ac|f", await Q($"select concat_ws('|', release_status, release_cover_url is null) from public.trelease where release_id = {id}"));
        await _owner.SubmitFormAsync($"/admin/music/{id}", new() { ["trackId"] = $"{track}", ["trackTitle"] = "Lakay", ["duration"] = "", ["status"] = "re" }, postUrl: $"/admin/music/{id}?handler=track");
        Assert.Equal("re|", await Q($"select concat(track_status, '|', track_duration_seconds) from public.ttrack where track_id = {track}"));
        Assert.Equal(8L, await Q("select count(*) from fans.admin_log where action like 'release.%' or action like 'track.%' or action like 'credit.%'"));
    }

    [DbFact]
    public async Task Problems_are_explained_and_only_catalog_admins_can_save()
    {
        var r = await _owner.SubmitMultipartAsync("/admin/music/new", new() { ["ReleaseTitle"] = "X", ["Type"] = "album", ["intent"] = "publish" }, []);
        Assert.Contains("Choose the label.", await r.Content.ReadAsStringAsync());
        r = await _owner.SubmitMultipartAsync("/admin/artists/new", new() { ["Name"] = "Y", ["Status"] = "ac", ["Language"] = "en", ["RoleId"] = "1", ["WebsiteUrl"] = "javascript:alert(1)" }, []);
        Assert.Contains("Links must start with https://", await r.Content.ReadAsStringAsync());
        Assert.Equal(0L, await Q("select count(*) from public.tartist where artist_name = 'Y'"));

        // The editor manages News and Community only.
        var editor = await SignInAsync("editor@example.com", "editor-pass-1");
        Assert.Equal("/admin", (await editor.GetAsync("/admin/music")).Location());
        Assert.Equal("/admin", (await editor.GetAsync("/admin/artists/5")).Location());
        Assert.DoesNotContain("Catalog to complete", await editor.GetStringAsync("/admin/figures"));
        Assert.Equal("not_allowed", await Q("select outcome from fans.fn_public_admin_release_save('00000000-0000-0000-0000-000000000006', null, 1, 't', 'album', null, null, null, 'ac', null, null, false, null, now())"));
        Assert.Equal("not_allowed", await Q("select fans.fn_public_admin_track_credit('00000000-0000-0000-0000-000000000006', 1160, 6, 'remove', now())"));
        Assert.Equal("not_allowed", await Q("select outcome from fans.fn_public_admin_artist_save('00000000-0000-0000-0000-000000000006', 5, 1, 'x', 1, 'ac', null, true, true, 'en', null, false, null, null, null, null, null, null, null, null, null, false, null, now())"));
    }

    [Theory]
    [InlineData("3:45", 225)]
    [InlineData("225", 225)]
    [InlineData("1:02:03", 3723)]
    [InlineData("", null)]
    public void Track_lengths_are_read_as_minutes_and_seconds(string text, int? seconds)
    {
        Assert.True(KreyolMusic.Core.Admin.CatalogAdminService.TryDuration(text, out var s));
        Assert.Equal(seconds, s);
        Assert.False(KreyolMusic.Core.Admin.CatalogAdminService.TryDuration("3:75", out _));
        Assert.False(KreyolMusic.Core.Admin.CatalogAdminService.TryDuration("abc", out _));
    }
}
