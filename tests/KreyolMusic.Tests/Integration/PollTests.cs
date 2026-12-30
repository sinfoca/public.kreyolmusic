using System.Net;
using System.Text.RegularExpressions;

namespace KreyolMusic.Tests.Integration;

/// <summary>Polls on community threads, posting before signing in, and sharing.</summary>
public sealed class PollTests : IAsyncLifetime
{
    private const string Thread = "/en/community/1/how-many-languages";
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _author = null!;
    private HttpClient _fan = null!;
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _author = await Fans.SignUpAsync(_factory, "author@example.com", "Author");
        _fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Ti Fan");
        _anon = _factory.Browser();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    /// <summary>Submits a form with one PollOptions field per answer, like the page does.</summary>
    private static async Task<HttpResponseMessage> SubmitAsync(HttpClient c, string page, string post, string[] answers,
        Dictionary<string, string>? fields = null)
    {
        var token = Regex.Match(await Html(c, page), "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var all = answers.Select(a => KeyValuePair.Create("PollOptions", a)).Concat(fields ?? []).Append(new("__RequestVerificationToken", token));
        return await c.PostAsync(post, new FormUrlEncodedContent(all));
    }

    private Task<HttpResponseMessage> StartAsync(params string[] answers) => SubmitAsync(_author, "/en/community", "/en/community", answers,
        new() { ["Title"] = "How many languages?", ["Body"] = "Tell us", ["TopicKey"] = "music" });

    private static Task ActivateAsync() => Fans.ScalarAsync("with u as (update fans.thread set status = 'active' returning 1) select count(*) from u");

    private static async Task<string> OptionAsync(string label) =>
        (await Fans.ScalarAsync("select option_id from fans.poll_option where label = @l", ("l", label)))!.ToString()!;

    private static async Task<HttpResponseMessage> VoteAsync(HttpClient c, string label) =>
        await c.SubmitFormAsync(Thread, new() { ["optionId"] = await OptionAsync(label), ["returnUrl"] = Thread }, "/en/social/thread/1/vote");

    [DbFact]
    public async Task A_fan_votes_once_and_can_change_it()
    {
        Assert.Equal(Thread, (await StartAsync("1", "2", " 3 ", "4+", "", "")).Location());
        await ActivateAsync();

        var html = await Html(_fan, Thread);
        Assert.Contains("Votes: 0", html);
        Assert.DoesNotContain("poll-share", html); // no results before voting

        Assert.Equal(Thread + "#poll", (await VoteAsync(_fan, "3")).Location());
        await VoteAsync(_author, "2");
        html = await Html(_fan, Thread);
        Assert.Contains("Votes: 2", html);
        Assert.Contains("50%", html);
        Assert.Single(Regex.Matches(html, "poll-option\" aria-pressed=\"true\""));

        await VoteAsync(_fan, "2");
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from fans.poll_vote"));
        Assert.Contains("100%", await Html(_fan, Thread));
        Assert.Contains("Poll · Votes: 2", await Html(_anon, "/en/community"));

        // Kept in the data download, and gone with the account.
        Assert.Contains("\"answer\": \"2\"", await Html(_fan, "/en/account/data"));
        await Fans.ExecAsync("delete from fans.member where email = 'fan@example.com'");
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.poll_vote"));
    }

    [DbFact]
    public async Task Bad_polls_and_votes_are_refused()
    {
        foreach (var answers in new[] { new[] { "only one" }, ["Yes", "yes"], ["a", new string('x', 81)], ["1", "2", "3", "4", "5", "6", "7"] })
        {
            var r = await StartAsync(answers);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Contains("A poll needs 2 to 6", await r.Content.ReadAsStringAsync());
        }
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.thread"));

        await StartAsync("1", "2");
        // Not approved yet: nobody else can vote. Nor for an answer of another poll.
        var token = new Dictionary<string, string> { ["optionId"] = await OptionAsync("1") };
        Assert.Equal(HttpStatusCode.NotFound, (await _fan.SubmitFormAsync("/en/community", token, "/en/social/thread/1/vote")).StatusCode);
        await ActivateAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await _fan.SubmitFormAsync(Thread, new() { ["optionId"] = "999" }, "/en/social/thread/1/vote")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _fan.PostAsync("/en/social/thread/1/vote", new FormUrlEncodedContent(token))).StatusCode);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.poll_vote"));
    }

    [DbFact]
    public async Task An_author_adds_a_poll_to_an_approved_thread_and_it_waits_for_approval()
    {
        await StartAsync();
        await ActivateAsync();
        Assert.Contains("Add a poll", await Html(_author, Thread));
        Assert.DoesNotContain("Add a poll", await Html(_fan, Thread));
        Assert.Equal(HttpStatusCode.Forbidden, (await SubmitAsync(_fan, Thread, Thread + "?handler=poll", ["1", "2"])).StatusCode);

        var bad = await SubmitAsync(_author, Thread, Thread + "?handler=poll", ["just one"]);
        Assert.Contains("just one", await bad.Content.ReadAsStringAsync());

        Assert.Equal(Thread, (await SubmitAsync(_author, Thread, Thread + "?handler=poll", ["Un", "De"])).Location());
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync(Thread)).StatusCode);

        // Moderators read the answers before approving, on the site and in the admin portal.
        await Fans.SetRoleAsync("fan@example.com", "moderator");
        Assert.Contains("<li>De (0)</li>", await Html(_fan, "/en/moderation"));
        var admin = _factory.Browser();
        await admin.SubmitFormAsync("/admin/sign-in", new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1" });
        Assert.Contains("<li>De (0)</li>", await Html(admin, "/admin/community"));

        // A moderator's change doesn't take it down; after a vote nobody can change it.
        await ActivateAsync();
        await SubmitAsync(_fan, Thread, Thread + "?handler=poll", ["Un", "Twa"]);
        Assert.Contains("Twa", await Html(_anon, Thread));
        await VoteAsync(_fan, "Twa");
        Assert.DoesNotContain("Change the poll", await Html(_author, Thread));
        await SubmitAsync(_author, Thread, Thread + "?handler=poll", ["Lòt", "Repons"]);
        Assert.Contains("Twa", await Html(_anon, Thread));
        Assert.Contains("already voted", await Html(_author, Thread));
    }

    [DbFact]
    public async Task A_visitor_can_vote_or_reply_first_and_sign_in_after()
    {
        await StartAsync("1", "2");
        await ActivateAsync();

        // A new fan votes, signs in, picks a name, and the vote is in.
        var r = await VoteAsync(_anon, "2");
        Assert.Equal("/en/sign-in?returnUrl=%2Fen%2Fsocial%2Fthread%2F1%2Fresume", r.Location());
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.poll_vote"));
        await _anon.SubmitFormAsync(r.Location(), new() { ["Email"] = "new@example.com" });
        r = await _anon.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("new@example.com") });
        Assert.Equal("/en/join", r.Location());
        r = await _anon.SubmitFormAsync("/en/join", new() { ["DisplayName"] = "Nouvo", ["PreferredLang"] = "en", ["AcceptTerms"] = "true" });
        Assert.Equal("/en/social/thread/1/resume", r.Location());
        Assert.Equal(Thread + "#poll", (await _anon.GetAsync(r.Location())).Headers.Location!.OriginalString);
        Assert.Contains("(Your answer)", await Html(_anon, Thread));
        // Opening the address again does nothing.
        Assert.Equal("/en/community/1#comments", (await _anon.GetAsync("/en/social/thread/1/resume")).Location());

        // A returning fan replies from another browser, with a reply too long for a single cookie.
        var other = _factory.Browser();
        var text = string.Concat(Enumerable.Repeat("日本語", 660));
        r = await other.SubmitFormAsync(Thread, new() { ["body"] = text, ["returnUrl"] = Thread }, "/en/social/thread/1/comment");
        await other.SubmitFormAsync(r.Location(), new() { ["Email"] = "fan@example.com" });
        r = await other.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("fan@example.com") });
        Assert.Equal("/en/social/thread/1/resume", r.Location());
        Assert.Equal(Thread + "#comment-1", (await other.GetAsync(r.Location())).Location());
        Assert.Equal(text, await Fans.ScalarAsync("select body from fans.comment"));
        Assert.Equal("inactive", await Fans.ScalarAsync("select status from fans.comment"));
    }

    [DbFact]
    public async Task Shared_threads_show_a_picture_of_the_question()
    {
        await StartAsync("1", "2");
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync("/community/1/share.png")).StatusCode); // not approved
        await ActivateAsync();
        var html = await Html(_anon, "/fr/community/1/how-many-languages");
        Assert.Contains("https://wa.me/?text=How%20many%20languages%3F%20http%3A%2F%2Flocalhost%2Ffr%2Fcommunity%2F1%2Fhow-many-languages", html);
        Assert.Contains("og:url\" content=\"http://localhost/fr/community/1/how-many-languages", html);
        var picture = Regex.Match(html, "og:image\" content=\"http://localhost(/community/1/share.png\\?v=[0-9a-f]+)\"").Groups[1].Value;
        var r = await _anon.GetAsync(picture);
        Assert.Equal("image/png", r.Content.Headers.ContentType!.MediaType);
        var png = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        Assert.InRange(png.Length, 5_000, 300_000); // WhatsApp skips large pictures

        // A title the fonts can't draw keeps the usual picture.
        await Fans.ExecAsync("update fans.thread set title = '何か国語を話しますか'");
        Assert.DoesNotContain("share.png", await Html(_anon, (await _anon.GetAsync("/ja/community/1")).Location()));
    }
}
