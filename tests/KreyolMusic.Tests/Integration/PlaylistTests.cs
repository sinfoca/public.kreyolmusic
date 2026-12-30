using System.Net;
using KreyolMusic.Web.Pages.Playlists;

namespace KreyolMusic.Tests.Integration;

public sealed class PlaylistTests : IAsyncLifetime
{
    private const string Flanm = "FLANM / Dug G"; // track 1160, plays nwZRQkga9vE
    private const string List = "/en/playlists/1/sunday-konpa";
    private const string Edit = "/en/account/playlists/edit/1";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    private static async Task<string> Csp(HttpClient c, string url) =>
        (await c.GetAsync(url)).Headers.GetValues("Content-Security-Policy").Single();

    private static async Task<HttpStatusCode> Status(HttpClient c, string url) => (await c.GetAsync(url)).StatusCode;

    private static Task<HttpResponseMessage> Song(HttpClient c, int track, string action) =>
        c.SubmitFormAsync(Edit, new() { ["track"] = track.ToString(), ["action"] = action }, Edit + "?handler=song");

    private static Task<HttpResponseMessage> Save(HttpClient c, string url, string title, bool shared = true, string about = "") =>
        c.SubmitFormAsync(url, new() { ["Title"] = title, ["Description"] = about, ["Shared"] = shared ? "true" : "false" });

    /// <summary>A fan with the playlist "Sunday Konpa": FLANM, then POU 2022.</summary>
    private async Task<HttpClient> FanWithPlaylistAsync()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan One");
        var r = await Save(fan, "/en/account/playlists/edit", "Sunday Konpa");
        Assert.Equal(Edit, r.Location());
        await Song(fan, 1160, "add");
        await Song(fan, 1161, "add");
        return fan;
    }

    [DbFact]
    public async Task A_fan_makes_a_playlist_and_anyone_with_the_link_can_play_it()
    {
        var fan = await FanWithPlaylistAsync();
        Assert.Contains("data-url=\"http://localhost" + List + "\"", await Html(fan, Edit));
        var anon = _factory.Browser();
        var html = await Html(anon, List);
        Assert.Contains("<title>Sunday Konpa | Kreyol Music</title>", html);
        Assert.Contains("By Fan One", html);
        Assert.Contains("Songs: 2", html);
        Assert.DoesNotContain("fan@example.com", html);
        Assert.DoesNotContain("<iframe", html); // nothing plays until asked
        // Shared with the address the visitor is on, while the canonical one stays kreyolmusic.com's.
        Assert.Contains("https://wa.me/?text=Sunday%20Konpa%20%7C%20Kreyol%20Music%20http%3A%2F%2Flocalhost%2Fen%2Fplaylists%2F1%2Fsunday-konpa", html);
        Assert.Contains("data-url=\"http://localhost" + List + "\"", html);
        Assert.Contains("og:url\" content=\"http://localhost" + List + "\"", html);
        Assert.Contains("<link rel=\"canonical\" href=\"http://localhost:5162" + List + "\"", html);
        Assert.Contains("covers/127.jpg", html);
        // Works by link at once, but stays out of search engines and off the public list until approved.
        Assert.Contains("<meta name=\"robots\" content=\"noindex", html);
        Assert.DoesNotContain("Sunday Konpa", await Html(anon, "/en/playlists"));

        // Playing the first song.
        html = await Html(anon, List + "?track=1");
        Assert.Contains("embed/nwZRQkga9vE?autoplay=1", html);
        // Only the chosen song is in the player; playlist-player.js starts the next one, told by YouTube's player script.
        Assert.DoesNotContain("playlist=", html);
        Assert.Contains("data-video=\"nwZRQkga9vE\"", html);
        Assert.Contains("/js/playlist-player.js", html);
        Assert.Contains("script-src 'self' https://www.youtube.com;", await Csp(anon, List + "?track=1"));
        Assert.Contains("script-src 'self';", await Csp(anon, List));
        Assert.Contains("<li aria-current=\"true\" data-video=\"nwZRQkga9vE\"", html);
    }

    [DbFact]
    public async Task Old_names_and_bad_song_numbers_redirect()
    {
        await FanWithPlaylistAsync();
        var anon = _factory.Browser();
        Assert.Equal(List, (await anon.GetAsync("/en/playlists/1")).Location());
        Assert.Equal(List + "?track=2", (await anon.GetAsync("/en/playlists/1/old-name?track=2")).Location());
        Assert.Equal(List, (await anon.GetAsync(List + "?track=9")).Location());
        Assert.Equal(HttpStatusCode.NotFound, await Status(anon, "/en/playlists/99/x"));
    }

    [DbFact]
    public async Task The_owner_reorders_and_removes_songs()
    {
        var fan = await FanWithPlaylistAsync();
        static bool FlanmFirst(string html) => html.IndexOf($"<strong>{Flanm}", StringComparison.Ordinal)
            < html.IndexOf("<strong>POU 2022", StringComparison.Ordinal);
        Assert.True(FlanmFirst(await Html(fan, List)));
        await Song(fan, 1161, "up");
        Assert.False(FlanmFirst(await Html(fan, List)));
        await Song(fan, 1161, "up"); // already first: nothing changes
        Assert.False(FlanmFirst(await Html(fan, List)));
        await Song(fan, 1161, "down");
        Assert.True(FlanmFirst(await Html(fan, List)));
        await Song(fan, 1160, "add"); // twice is once
        await Song(fan, 1161, "remove");
        var html = await Html(fan, List);
        Assert.Contains("Songs: 1", html);
        Assert.DoesNotContain("POU 2022", html);
    }

    [DbFact]
    public async Task The_edit_page_finds_songs_that_can_be_played()
    {
        var fan = await FanWithPlaylistAsync();
        var html = await Html(fan, Edit + "?q=flanm");
        Assert.Contains("In the list", html);
        html = await Html(fan, Edit + "?q=lawon"); // 2 LAWON has no YouTube link
        Assert.Contains("Nothing found for", html);
        Assert.DoesNotContain("2 LAWON", await Html(fan, Edit));
        foreach (var track in new[] { 1002, 1003, 1004, 9999 }) // unplayable, unreleased, removed, unknown
            Assert.Equal(HttpStatusCode.NotFound, (await Song(fan, track, "add")).StatusCode);
    }

    [DbFact]
    public async Task The_edit_page_offers_songs_and_artists_to_start_from()
    {
        const string Songs = "/en/account/playlists/songs/1";
        var fan = await FanWithPlaylistAsync();
        await Song(fan, 1160, "remove");
        var html = await Html(fan, Edit);
        Assert.Contains("Songs to try", html);
        Assert.Contains("data-video=\"nwZRQkga9vE\"", html);
        Assert.Contains($"href=\"{Edit}?artist=5#add\"", html); // DUG G
        Assert.DoesNotContain("Hidden Artist", html);
        Assert.DoesNotContain("Woklo", html); // public, but without a song to add

        // One artist's songs. Adding one comes back to them.
        html = await Html(fan, Edit + "?artist=5");
        Assert.Contains($"action=\"{Edit}?artist=5&amp;handler=song\"", html);
        var r = await fan.SubmitFormAsync(Edit, new() { ["track"] = "1160", ["action"] = "add" }, Edit + "?artist=5&handler=song");
        Assert.Equal(Edit + "?artist=5#add", r.Location());
        Assert.Contains("DUG G", await Html(fan, Edit + "?artists=all"));

        // Misspelled, with a note that it is a guess; the script asks for this part of the page alone.
        html = await Html(fan, Songs + "?q=flamn");
        Assert.Contains("These are the closest", html);
        Assert.Contains(Flanm, html);
        Assert.DoesNotContain("<html", html);
        Assert.DoesNotContain("These are the closest", await Html(fan, Songs + "?q=flan"));
        Assert.DoesNotContain("<script>", await Html(fan, Songs + "?q=%3Cscript%3E"));

        var other = await Fans.SignUpAsync(_factory, "other@example.com", "Fan Two");
        Assert.Equal(HttpStatusCode.NotFound, await Status(other, Songs));
        Assert.StartsWith("/en/sign-in", (await _factory.Browser().GetAsync(Songs)).Location());
    }

    [DbFact]
    public async Task The_plus_beside_a_song_adds_it_and_returns_to_the_music()
    {
        var fan = await FanWithPlaylistAsync();
        await Song(fan, 1160, "remove");
        const string album = "/en/music/releases/127/kreyol-music-25th-year-vol-2";
        Assert.Contains("href=\"/en/playlists/add?track=1160\"", await Html(fan, album));
        Assert.Contains("/en/playlists/add?track=1160&amp;back=%2Fen%2Fmusic%3Fq%3Dflanm", await Html(fan, "/en/music?q=flanm"));

        var r = await fan.SubmitFormAsync("/en/playlists/add?track=1160", new() { ["playlist"] = "1" });
        Assert.Equal(album, r.Location());
        Assert.Contains("was added to", await Html(fan, album));
        Assert.Contains("Songs: 2", await Html(fan, List));

        // Into a new playlist, which then opens for editing.
        r = await fan.SubmitFormAsync("/en/playlists/add?track=1160&back=%2Fen%2Fmusic", new() { ["title"] = "Second" });
        Assert.Equal("/en/account/playlists/edit/2", r.Location());
        Assert.Contains("Songs: 1", await Html(fan, "/en/playlists/2/second"));
        // Never sends anyone to another site.
        await Song(fan, 1160, "remove");
        r = await fan.SubmitFormAsync("/en/playlists/add?track=1160&back=https%3A%2F%2Fevil.example", new() { ["playlist"] = "1" });
        Assert.Equal(album, r.Location());
    }

    [DbFact]
    public async Task Signed_out_visitors_sign_in_first()
    {
        var anon = _factory.Browser();
        var r = await anon.GetAsync("/en/playlists/add?track=1160");
        Assert.Equal("/en/sign-in?returnUrl=%2Fen%2Fplaylists%2Fadd%3Ftrack%3D1160", r.Location());
        Assert.StartsWith("/en/sign-in", (await anon.GetAsync("/en/account/playlists")).Location());
    }

    [DbFact]
    public async Task Other_fans_cannot_change_a_playlist_or_open_a_private_one()
    {
        var fan = await FanWithPlaylistAsync();
        var other = await Fans.SignUpAsync(_factory, "other@example.com", "Fan Two");
        Assert.Equal(HttpStatusCode.NotFound, await Status(other, Edit));
        const string mine = "/en/account/playlists/edit"; // a page of theirs, for its form token
        foreach (var handler in new[] { "?handler=song", "?handler=delete", "" })
        {
            var r = await other.SubmitFormAsync(mine, new() { ["track"] = "1160", ["action"] = "remove", ["Title"] = "Stolen" }, Edit + handler);
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        }
        // The same post to /playlists/add, naming someone else's playlist.
        await other.SubmitFormAsync("/en/playlists/add?track=1160", new() { ["playlist"] = "1" });
        Assert.Contains("Songs: 2", await Html(other, List));

        await Save(fan, Edit, "Sunday Konpa", shared: false);
        Assert.Equal(HttpStatusCode.NotFound, await Status(other, List));
        Assert.Equal(HttpStatusCode.NotFound, await Status(_factory.Browser(), List));
        var html = await Html(fan, List);
        Assert.Contains("Only you can see this playlist.", html);
        Assert.DoesNotContain("wa.me", html);
    }

    [DbFact]
    public async Task Moderators_list_playlists_and_take_them_down()
    {
        var fan = await FanWithPlaylistAsync();
        var mod = await Fans.SignUpAsync(_factory, "mod@example.com", "Mod");
        Assert.NotEqual(HttpStatusCode.OK, await Status(mod, "/en/moderation/playlists"));
        await Fans.SetRoleAsync("mod@example.com", "moderator");
        Task<HttpResponseMessage> Set(string tab, string to) => mod.SubmitFormAsync("/en/moderation/playlists?review=" + tab,
            new() { ["id"] = "1", ["to"] = to }, "/en/moderation/playlists?handler=set&tab=" + tab);

        var anon = _factory.Browser();
        Assert.DoesNotContain(List, await Html(anon, "/en"));
        await Set("new", "listed");
        Assert.Contains(List, await Html(anon, "/en"));
        Assert.Contains(List, await Html(anon, "/en/playlists"));
        Assert.Contains(List, await Html(anon, "/en/music"));
        Assert.DoesNotContain("noindex", await Html(anon, List));

        // A new name needs a new look; a new song doesn't.
        await Song(fan, 1161, "remove");
        Assert.Contains(List, await Html(anon, "/en/playlists"));
        await Save(fan, Edit, "Sunday Konpa", about: "Changed");
        Assert.DoesNotContain(List, await Html(anon, "/en/playlists"));

        await Set("new", "hidden");
        Assert.Equal(HttpStatusCode.NotFound, await Status(anon, List));
        Assert.Contains("A moderator took this playlist down", await Html(fan, List));
        // Editing it doesn't bring it back.
        await Save(fan, Edit, "Sunday Konpa", about: "Again");
        Assert.Equal(HttpStatusCode.NotFound, await Status(anon, List));
        await Set("hidden", "new");
        Assert.Equal(HttpStatusCode.OK, await Status(anon, List));
    }

    [DbFact]
    public async Task Names_are_checked_and_shown_as_text()
    {
        var fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan One");
        var r = await Save(fan, "/en/account/playlists/edit", "   ");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("Give the playlist a name", await r.Content.ReadAsStringAsync());
        Assert.Contains("Give the playlist a name",
            await (await Save(fan, "/en/account/playlists/edit", new string('a', 81))).Content.ReadAsStringAsync());
        await Save(fan, "/en/account/playlists/edit", "<script>alert(1)</script>", about: "<b>x</b>");
        var html = await Html(_factory.Browser(), "/en/playlists/1/script-alert-1-script");
        Assert.DoesNotContain("<script>alert", html);
        Assert.DoesNotContain("<b>x</b>", html);
    }

    [DbFact]
    public async Task A_playlist_holds_100_songs_and_a_fan_50_playlists()
    {
        var fan = await FanWithPlaylistAsync();
        await Fans.ExecAsync("insert into fans.playlist_track (playlist_id, track_id, position) select 1, 90000 + i, 10 + i from generate_series(1, 98) i");
        await Song(fan, 1161, "remove");
        await Fans.ExecAsync("insert into fans.playlist_track (playlist_id, track_id, position) values (1, 99999, 500)");
        await Song(fan, 1161, "add");
        Assert.Contains("A playlist can have up to 100 songs.", await Html(fan, Edit));

        await Fans.ExecAsync("insert into fans.playlist (member_id, title) select member_id, 'x' from fans.member, generate_series(1, 49)");
        var r = await Save(fan, "/en/account/playlists/edit", "One more");
        Assert.Contains("You can have up to 50 playlists.", await r.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Deleting_and_the_data_download_cover_playlists()
    {
        var fan = await FanWithPlaylistAsync();
        var json = await Html(fan, "/en/account/data");
        Assert.Contains("\"Sunday Konpa\"", json);
        Assert.Contains("1161", json);
        var r = await fan.SubmitFormAsync(Edit, new(), Edit + "?handler=delete");
        Assert.Equal("/en/account/playlists", r.Location());
        Assert.Equal(HttpStatusCode.NotFound, await Status(_factory.Browser(), List));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.playlist_track"));

        await Save(fan, "/en/account/playlists/edit", "Again");
        await Fans.ExecAsync("select fans.fn_public_fan_member_delete((select member_id from fans.member limit 1))");
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.playlist"));
    }

    [DbFact]
    public async Task Fans_comment_on_a_shared_playlist_and_a_moderator_approves_it()
    {
        const string Feed = "/api/social/playlist/1";
        var owner = await FanWithPlaylistAsync();
        var fan = await Fans.SignUpAsync(_factory, "two@example.com", "Fan Two");
        var anon = _factory.Browser();
        var r = await fan.SubmitFormAsync(List, new() { ["body"] = "Bon seleksyon!", ["returnUrl"] = List },
            "/en/social/playlist/1/comment");
        Assert.Equal(List + "#comment-1", r.Location());
        Assert.Contains("Waiting for approval", await Html(fan, List));
        Assert.DoesNotContain("Bon seleksyon!", await Html(anon, List));
        Assert.DoesNotContain("Bon seleksyon!", await Html(owner, List));
        Assert.DoesNotContain("Bon seleksyon!", await Html(anon, Feed));

        var mod = await Fans.SignUpAsync(_factory, "mod@example.com", "Mod");
        await Fans.SetRoleAsync("mod@example.com", "moderator");
        Assert.Contains("href=\"/en/playlists/1#comment-1\"", await Html(mod, "/en/moderation"));
        await mod.SubmitFormAsync("/en/moderation", new() { ["kind"] = "comment", ["id"] = "1", ["status"] = "active" },
            "/en/moderation?handler=set&tab=inactive");
        Assert.Contains("Bon seleksyon!", await Html(anon, List));
        Assert.Contains("Bon seleksyon!", await Html(anon, Feed));
        await fan.SubmitFormAsync(List, new() { ["emoji"] = "fire", ["returnUrl"] = List }, "/en/social/playlist/1/react");
        Assert.Contains("\"fire\":1", await Html(anon, Feed));

        // A private list has no comments, not even for its owner, and takes no new ones.
        await Save(owner, Edit, "Sunday Konpa", shared: false);
        Assert.DoesNotContain("id=\"comments\"", await Html(owner, List));
        Assert.Equal(HttpStatusCode.NotFound, await Status(anon, Feed));
        r = await fan.SubmitFormAsync("/en/community", new() { ["body"] = "Hello?" }, "/en/social/playlist/1/comment");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);

        // They go with the playlist.
        await owner.SubmitFormAsync(Edit, new(), Edit + "?handler=delete");
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.comment"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.reaction"));
    }

    [DbFact]
    public async Task A_visitor_starts_a_playlist_from_a_shared_one_and_signs_up_to_save_it()
    {
        const string Copy = "/en/playlists/copy?from=1";
        var owner = await FanWithPlaylistAsync();
        var visitor = _factory.Browser();
        var html = await Html(visitor, List);
        Assert.Contains("Make your own playlist", html);
        Assert.Contains($"href=\"{Copy}\"", html);
        Assert.DoesNotContain("Make your own playlist", await Html(owner, List));

        html = await Html(visitor, Copy);
        Assert.Contains("You sign in when you save", html);
        Assert.Contains("name=\"tracks\" value=\"1160\" checked", html);
        var r = await visitor.SubmitFormAsync(Copy, new() { ["title"] = "Mine" });
        Assert.Contains("Choose at least one song.", await r.Content.ReadAsStringAsync());
        Assert.Contains("Give the playlist a name", await (await visitor.SubmitFormAsync(Copy, new() { ["title"] = " ", ["tracks"] = "1160" }))
            .Content.ReadAsStringAsync());

        // Saved after signing up and choosing a name: only the song that was kept.
        r = await visitor.SubmitFormAsync(Copy, new() { ["title"] = "Mine", ["tracks"] = "1161" });
        Assert.StartsWith("/en/sign-in?returnUrl=", r.Location());
        await visitor.SubmitFormAsync(r.Location()!, new() { ["Email"] = "new@example.com", ["ReturnUrl"] = Uri.UnescapeDataString(r.Location()!.Split('=', 2)[1]) }, "/en/sign-in");
        r = await visitor.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("new@example.com") });
        for (var hops = 0; r.Location() is { } to && to != "/en/join" && hops < 3; hops++) r = await visitor.GetAsync(to);
        r = await visitor.SubmitFormAsync("/en/join", new() { ["DisplayName"] = "Newcomer", ["PreferredLang"] = "en", ["SiteId"] = "", ["AcceptTerms"] = "true" });
        Assert.Equal(Copy + "&handler=resume", r.Location());
        r = await visitor.GetAsync(r.Location());
        Assert.Equal("/en/account/playlists/edit/2", r.Location());
        Assert.Contains("Your playlist is ready.", await Html(visitor, r.Location()!));
        Assert.Equal("1161", await Fans.ScalarAsync("select string_agg(track_id::text, ',') from fans.playlist_track where playlist_id = 2"));
        Assert.Equal("new", await Fans.ScalarAsync("select review from fans.playlist where playlist_id = 2"));
        // Going back to that address doesn't save it twice.
        Assert.Equal(Copy, (await visitor.GetAsync(Copy + "&handler=resume")).Location());
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from fans.playlist"));

        // Signed in it saves at once; a private or unknown playlist can't be copied.
        Assert.Equal("/en/account/playlists/edit/3", (await visitor.SubmitFormAsync(Copy, new() { ["title"] = "Two", ["tracks"] = "1160" })).Location());
        await Save(owner, Edit, "Sunday Konpa", shared: false);
        Assert.Equal(HttpStatusCode.NotFound, await Status(visitor, Copy));
        Assert.Equal(HttpStatusCode.NotFound, await Status(visitor, "/en/playlists/copy?from=99"));
        Assert.Equal("not_found", await Fans.ScalarAsync("select outcome from fans.fn_public_playlist_copy((select member_id from fans.member where email = 'new@example.com'), 1, 'x', array[1160], now())"));
    }
}
