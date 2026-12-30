using System.Net;

namespace KreyolMusic.Tests.Integration;

/// <summary>What to read next under a thread, and the question of the week that admins pin.</summary>
public sealed class ReadNextTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        _anon = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        if (r.StatusCode == HttpStatusCode.MovedPermanently) r = await c.GetAsync(r.Location()); // adds the title to the address
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    private static async Task<long> ThreadAsync(string title, string? topic = null, int? siteId = null, string body = "b", string status = "active") =>
        (long)(await Fans.ScalarAsync("""
            insert into fans.thread (member_id, title, body, topic_key, site_id, status)
            select member_id, @t, @b, nullif(@k, ''), nullif(@s, 0), @st from fans.member where email = 'fan@example.com' returning thread_id
            """, ("t", title), ("b", body), ("k", topic ?? ""), ("s", siteId ?? 0), ("st", status)))!;

    /// <summary>The part of the page after "Something to read next".</summary>
    private async Task<string> NextAsync(long id, string lang = "en")
    {
        var html = await Html(_anon, $"/{lang}/community/{id}");
        return html[html.IndexOf("class=\"read-next\"", StringComparison.Ordinal)..];
    }

    private async Task<HttpClient> AdminAsync(string email = "owner@example.com", string password = "owner-pass-1")
    {
        var admin = _factory.Browser();
        await admin.SubmitFormAsync("/admin/sign-in", new() { ["email"] = email, ["password"] = password });
        return admin;
    }

    [DbFact]
    public async Task Threads_on_the_same_topic_come_first_and_hidden_ones_never_show()
    {
        var id = await ThreadAsync("Griot recipe", "food", 1);
        await ThreadAsync("Bouyon recipe", "food", 5);
        await ThreadAsync("Haiti trip", "travel", 1);
        await ThreadAsync("Job in Dominica", "business-jobs", 5);
        await ThreadAsync("Old travel plan", "travel", 5);
        await ThreadAsync("Waiting for approval", "food", 1, status: "inactive");

        var next = await NextAsync(id);
        Assert.Contains("Something to read next", next);
        Assert.True(next.IndexOf("Bouyon recipe", StringComparison.Ordinal) < next.IndexOf("Haiti trip", StringComparison.Ordinal));
        Assert.Equal(3, next.Split("<li class=\"thread\">").Length - 1);
        Assert.DoesNotContain("Waiting for approval", next);
        Assert.DoesNotContain("Griot recipe", next);
    }

    [DbFact]
    public async Task Song_is_by_an_artist_the_thread_names_and_plays_on_its_album()
    {
        // Dixie Band is credited only on track 2 of release 127; accents and capitals don't matter.
        var id = await ThreadAsync("Who remembers Díxie Band?", "music");
        var next = await NextAsync(id);
        Assert.Contains("/en/music/releases/127/kreyol-music-25th-year-vol-2?track=2\"", next);
        Assert.Contains("DIXIE BAND", next);

        // A thread about nothing we have still gets a song that can be played.
        next = await NextAsync(await ThreadAsync("Good morning everyone"));
        Assert.Contains("/en/music/releases/127/", next);
    }

    [DbFact]
    public async Task One_word_artist_names_count_only_under_music_topics()
    {
        var music = await ThreadAsync("I love Woklo", "music");
        var other = await ThreadAsync("I love Woklo", "food");
        const string sql = "select count(*) from fans.fn_public_social_thread_artists(@id)";
        Assert.Equal(1L, await Fans.ScalarAsync(sql, ("id", music)));
        Assert.Equal(0L, await Fans.ScalarAsync(sql, ("id", other)));
        var part = await ThreadAsync("The Dixie Bandits", "music"); // whole words only
        Assert.Equal(0L, await Fans.ScalarAsync(sql, ("id", part)));
    }

    [DbFact]
    public async Task Article_fits_the_topic_and_the_words_of_the_title()
    {
        Assert.Contains("/en/news/1700/", await NextAsync(await ThreadAsync("My griot", "food")));
        // Both are in Music & Dance; without shared words the newest, Makaya, wins.
        Assert.Contains("/en/news/1538/", await NextAsync(await ThreadAsync("Hello all", "music")));
        var cadence = await ThreadAsync("What is cadence-lypso?", "music");
        Assert.Contains("/en/news/1372/", await NextAsync(cadence));
        Assert.Contains("Lire un article", await NextAsync(cadence, "fr"));
        // Odd characters in a title are only text.
        await NextAsync(await ThreadAsync("It's 'quoted' & | ! \\ (:*) <b>", "music"));
    }

    [DbFact]
    public async Task Admin_pins_one_question_and_can_replace_or_unpin_it()
    {
        var first = await ThreadAsync("What is your first konpa memory?", "music", body: "Tell us the song.");
        var second = await ThreadAsync("Best soup joumou?", "food");
        Assert.DoesNotContain("Question of the week", await Html(_anon, "/en/community"));

        var admin = await AdminAsync();
        Assert.Contains("Make question of the week", await Html(admin, "/admin/community?status=active"));
        Task<HttpResponseMessage> Pin(long id) => admin.SubmitFormAsync("/admin/community?status=active",
            new() { ["id"] = id.ToString() }, "/admin/community?handler=question");
        Assert.Equal(HttpStatusCode.Redirect, (await Pin(first)).StatusCode);

        var page = await Html(_anon, "/en/community");
        Assert.Contains("Question of the week", page);
        Assert.Contains("Tell us the song.", page);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "What is your first konpa memory")); // not in the list too
        Assert.DoesNotContain("Question of the week", await Html(_anon, "/en/community?topic=music"));
        Assert.Contains("What is your first konpa memory", await Html(_anon, "/en/community?topic=music"));
        Assert.Contains("Kesyon semèn nan", await Html(_anon, "/ht/community"));
        Assert.Contains("Question of the week", await Html(_anon, $"/en/community/{first}"));

        await Pin(second);
        page = await Html(_anon, "/en/community");
        Assert.True(page.IndexOf("Best soup joumou", StringComparison.Ordinal) < page.IndexOf("What is your first konpa memory", StringComparison.Ordinal));
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from fans.weekly_question"));

        // Taken down: gone from the top. Pinning a thread that isn't live is refused.
        await Fans.ExecAsync("update fans.thread set status = 'inactive' where thread_id = @id", ("id", second));
        Assert.DoesNotContain("Question of the week", await Html(_anon, "/en/community"));
        await Pin(first);
        Assert.Equal(HttpStatusCode.BadRequest, (await Pin(second)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Pin(999)).StatusCode);
        Assert.Contains("Question of the week", await Html(_anon, "/en/community"));

        await admin.SubmitFormAsync("/admin/community", new(), "/admin/community?handler=question");
        Assert.DoesNotContain("Question of the week", await Html(_anon, "/en/community"));
        Assert.Equal("question.unpin", await Fans.ScalarAsync("select action from fans.admin_log order by log_id desc limit 1"));
    }

    [DbFact]
    public async Task Only_admins_of_the_community_section_can_pin()
    {
        var id = await ThreadAsync("A thread to pin", "music");
        // Joel is a contributor, not an admin.
        Assert.Equal("not_allowed", await Fans.ScalarAsync(
            "select fans.fn_public_admin_question_set('00000000-0000-0000-0000-000000000002', @id, now())", ("id", id)));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.weekly_question"));
    }
}
