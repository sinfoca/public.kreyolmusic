using System.Net;
using System.Text.RegularExpressions;

namespace KreyolMusic.Tests.Integration;

/// <summary>The badge, reviews, reports and notices of the business directory (database/fans/038_business_trust.sql).</summary>
public sealed partial class BusinessTrustTests : IAsyncLifetime
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    private static readonly byte[] Pdf = "%PDF-1.4 a registration"u8.ToArray();
    private const string Page = "/en/marketplace/1/lakay-restaurant";
    private const string Badges = "/admin/business/badges", Reports = "/admin/business/reports", Reviews = "/admin/business/reviews";

    private readonly KreyolWebFactory _factory = new();
    private HttpClient _owner = null!, _buyer = null!, _anon = null!, _team = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _owner = await Fans.SignUpAsync(_factory, "shop@example.com", "Rose Owner");
        _buyer = await Fans.SignUpAsync(_factory, "buyer@example.com", "Marie-Ange Pierre");
        _anon = _factory.Browser();
        _team = _factory.Browser();
        await _team.AdminSignInAsync(_factory, new() { ["email"] = "owner@example.com", ["password"] = "owner-pass-1" });
        await ListAsync("Lakay Restaurant");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task ListAsync(string name)
    {
        Assert.Equal("/en/account/stores", (await _owner.SubmitBusinessAsync("/en/account/stores/edit", Shop(name))).Location());
        await Fans.ExecAsync("update fans.store set status = 'active', approved_at = '2026-11-01', trial_ends_at = '2027-06-01'");
    }

    private static Dictionary<string, string> Shop(string name, string phone = "+1 514 555 0199", string tagline = "Griot and pikliz") => new()
    {
        ["CategoryId"] = "2", ["SubcategoryId"] = "201", ["Name"] = name, ["CountryCode"] = "CA", ["City"] = "Montréal",
        ["Address"] = "123 rue Saint-Denis", ["Phone"] = phone, ["SiteId"] = "0", ["Tagline"] = tagline, ["Ways"] = "visit", ["MainWay"] = "visit",
    };

    private static Dictionary<string, string> Note(int stars = 5, string body = "Hot, on time and enough for eight.") => new()
    {
        ["Stars"] = stars.ToString(), ["Bought"] = "griot platter", ["Month"] = "2026-11", ["Body"] = body, ["Honest"] = "true",
    };

    private static Task<HttpResponseMessage> Review(HttpClient who, Dictionary<string, string> note, byte[]? receipt = null, long store = 1) =>
        who.SubmitMultipartAsync($"/en/marketplace/{store}/review/new", note, receipt is null ? null : ("Receipt", "r.png", receipt));

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    [GeneratedRegex("name=\"seen\" value=\"([^\"]+)\"")] private static partial Regex Seen();
    [GeneratedRegex("/admin/business/files/([0-9a-f-]{36})")] private static partial Regex FileLink();

    /// <summary>Sends one of the team's forms as the page offers it.</summary>
    private async Task<string> Act(string page, string handler, Dictionary<string, string> form, params string[] done)
    {
        var seen = Seen().Match(await _team.GetStringAsync(page)).Groups[1].Value;
        var fields = new Dictionary<string, string>(form);
        if (seen.Length > 0) fields.TryAdd("seen", WebUtility.HtmlDecode(seen));
        for (var i = 0; i < done.Length; i++) fields[$"done[{i}]"] = done[i];
        var r = await _team.SubmitFormAsync(page, fields, $"{page}?handler={handler}");
        Assert.Equal(page, r.Location());
        return await Html(_team, page);
    }

    private Task<string> Decide(string act, long id = 1, string? reason = null, bool receipt = false) =>
        Act(Reviews, "decide", new() { ["id"] = id.ToString(), ["act"] = act, ["reason"] = reason ?? "", ["receipt"] = receipt ? "true" : "false" });

    private Task<HttpResponseMessage> AskBadge(string place = "address", string business = "registration", params (string, string, byte[])[] files) =>
        _owner.SubmitMultipartAsync("/en/account/stores/1/verify", new() { ["Phone"] = "+1 514 555 0199", ["BestTime"] = "after 2 pm", ["PlaceKind"] = place, ["BusinessKind"] = business }, files);

    private async Task GiveBadge()
    {
        Assert.Equal("/en/account/stores/1/verify", (await AskBadge("city", "video")).Location());
        await Act(Badges, "decide", new() { ["id"] = "1", ["act"] = "give" }, "phone", "place", "business");
    }

    private int MailsTo(string email, string subject) => _factory.Email.Sent.Count(m => m.To == email && m.Subject.Contains(subject));

    [DbFact]
    public async Task A_review_waits_for_the_team_then_shows_with_a_short_name()
    {
        Assert.Contains("/sign-in", (await _anon.GetAsync("/en/marketplace/1/review/new")).Location());
        Assert.Contains("No reviews yet", await Html(_anon, Page));
        Assert.Contains("Please confirm", await (await Review(_buyer, Note().Where(f => f.Key != "Honest").ToDictionary())).Content.ReadAsStringAsync());
        Assert.Equal("/en/marketplace/1/review/new?sent=true", (await Review(_buyer, Note(), Png)).Location());
        Assert.Contains("Thank you!", await Html(_buyer, "/en/marketplace/1/review/new?sent=true"));
        Assert.DoesNotContain("Hot, on time", await Html(_anon, Page));

        var waiting = await Html(_team, Reviews);
        Assert.Contains("Hot, on time", waiting);
        var receipt = FileLink().Match(waiting).Value;
        Assert.Equal("image/png", (await _team.GetAsync(receipt)).Content.Headers.ContentType!.MediaType);
        Assert.NotEqual(HttpStatusCode.OK, (await _anon.GetAsync(receipt)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await _owner.GetAsync(receipt)).StatusCode);

        Assert.Contains("on the page", await Decide("show", receipt: true));
        var page = await Html(_anon, Page);
        Assert.Contains("Hot, on time", page);
        Assert.Contains("Marie-Ange P.", page);
        Assert.DoesNotContain("Pierre", page);
        Assert.Contains("Receipt checked", page);
        Assert.Contains("New: 1 review", page); // too few for a grade
        Assert.DoesNotContain("big-grade", page);
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.store_private_file"));
        Assert.Equal(1, MailsTo("buyer@example.com", "is on the page"));
        Assert.Equal(1, MailsTo("shop@example.com", "A new review"));
        Assert.Equal("business.review.show", await Fans.ScalarAsync("select action from fans.admin_log order by log_id desc limit 1"));
    }

    [DbFact]
    public async Task One_review_per_member_and_a_changed_one_is_read_again()
    {
        await Review(_buyer, Note());
        await Decide("show");
        await Review(_buyer, Note(1, "It got much worse."));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.store_review"));
        Assert.DoesNotContain("much worse", await Html(_anon, Page));
        await Decide("show");
        Assert.Contains("much worse", await Html(_anon, Page));

        await _buyer.SubmitFormAsync("/en/marketplace/1/review/new", new(), "/en/marketplace/1/review/new?handler=Delete");
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.store_review"));
    }

    [DbFact]
    public async Task Owners_cannot_review_their_own_business()
    {
        Assert.Contains("can’t review your own business", await Html(_owner, "/en/marketplace/1/review/new"));
        Assert.Equal("own", await Fans.ScalarAsync("select fans.fn_public_trust_review_save(1, (select member_id from fans.store), 5, 'food', '2026-11-01', 'Great', null, null, now())"));
    }

    [DbFact]
    public async Task A_grade_needs_three_reviews_and_best_rated_sorts_by_it()
    {
        await ListAsync("Soley Wear");
        await Fans.ExecAsync("""
            insert into fans.member (email, display_name, status) select 'm' || n || '@example.com', 'Member ' || n, 'active' from generate_series(1, 3) n;
            insert into fans.store_review (store_id, member_id, stars, bought, bought_on, body, status, created_at, updated_at)
            select 1, member_id, case email when 'm1@example.com' then 4 else 5 end, 'food', '2026-11-01', 'Good food', 'shown', now(), now() from fans.member where email like 'm_@example.com';
            """);
        var page = await Html(_anon, Page);
        Assert.Contains("<strong>4.7</strong>", page);
        Assert.Contains("3 reviews", page);
        static int At(string html, string name) => html.IndexOf($"<strong>{name}</strong>", StringComparison.Ordinal);
        var newest = await Html(_anon, "/en/marketplace");
        Assert.True(At(newest, "Soley Wear") < At(newest, "Lakay Restaurant"));
        var best = await Html(_anon, "/en/marketplace?sort=rated");
        Assert.True(At(best, "Lakay Restaurant") < At(best, "Soley Wear"));
        Assert.Contains("4,7", await Html(_anon, "/fr/marketplace/1/lakay-restaurant"));
        await Fans.ExecAsync("update fans.member set status = 'suspended' where email = 'm1@example.com'");
        Assert.DoesNotContain("4.7", await Html(_anon, Page));
    }

    [DbFact]
    public async Task The_badge_needs_every_check_and_the_papers_are_deleted()
    {
        Assert.Contains("Please add the photo", await (await AskBadge()).Content.ReadAsStringAsync());
        Assert.Contains("PDF", await (await AskBadge("address", "registration", ("Place", "a.txt", "hello"u8.ToArray()), ("Business", "b.pdf", Pdf))).Content.ReadAsStringAsync());
        Assert.Equal("/en/account/stores/1/verify", (await AskBadge("address", "registration", ("Place", "a.png", Png), ("Business", "b.pdf", Pdf))).Location());
        Assert.Contains("within 5 working days", await Html(_owner, "/en/account/stores/1/verify"));
        Assert.Contains("Not verified yet", await Html(_anon, Page));

        var desk = await Html(_team, Badges);
        Assert.Contains("+15145550199, after 2 pm", desk);
        Assert.Equal(2, FileLink().Matches(desk).Count);
        Assert.Contains("Tick every line", await Act(Badges, "decide", new() { ["id"] = "1", ["act"] = "give" }, "phone", "place"));
        Assert.Equal("invalid", await Fans.ScalarAsync("select fans.fn_public_trust_admin_request_decide(a.user_id, q.request_id, q.updated_at, 'give', array['phone'], null, null, now()) from fans.admin_access a, fans.store_badge_request q where a.is_owner"));

        // More is asked, and the owner answers with a new paper only.
        Assert.Contains("message to the owner first", await Act(Badges, "decide", new() { ["id"] = "1", ["act"] = "ask" }));
        await Act(Badges, "decide", new() { ["id"] = "1", ["act"] = "ask", ["message"] = "The name can't be read." }, "phone", "place");
        Assert.Contains("The name can't be read.", await Html(_owner, "/en/account/stores/1/verify"));
        Assert.Equal(1, MailsTo("shop@example.com", "something more"));
        Assert.Equal("/en/account/stores/1/verify", (await AskBadge("address", "registration", ("Business", "b.png", Png))).Location());
        Assert.Equal("{phone,place}", await Fans.ScalarAsync("select done::text from fans.store_badge_request"));

        Assert.Contains("now has the badge", await Act(Badges, "decide", new() { ["id"] = "1", ["act"] = "give" }, "phone", "place", "business"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.store_private_file"));
        var page = await Html(_anon, Page);
        Assert.Contains("Verified by Kreyol Music", page);
        Assert.Contains("Checked on 21 December 2026", page);
        Assert.Contains("We confirmed the address", page);
        Assert.Contains("We saw the business registration", page);
        Assert.Contains("until 21 December 2027", await Html(_owner, "/en/account/stores/1/verify"));
        Assert.Contains("Lakay Restaurant", await Html(_anon, "/en/marketplace?verified=true"));

        _factory.Time.Advance(TimeSpan.FromDays(366));
        await Fans.ExecAsync("update fans.store set trial_ends_at = '2029-01-01'");
        Assert.Contains("Not verified yet", await Html(_anon, Page));
        Assert.DoesNotContain("<strong>Lakay Restaurant</strong>", await Html(_anon, "/en/marketplace?verified=true"));
    }

    [DbFact]
    public async Task A_new_phone_number_hides_the_badge_until_the_team_checks_it()
    {
        await GiveBadge();
        Assert.Contains("the badge is hidden until", await Html(_owner, "/en/account/stores/edit/1"));
        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", Shop("Lakay Restaurant", tagline: "New words"));
        Assert.Contains("Verified by Kreyol Music", await Html(_anon, Page));

        await _owner.SubmitBusinessAsync("/en/account/stores/edit/1", Shop("Lakay Restaurant", "+1 514 555 0111"));
        Assert.Contains("so the badge is hidden", await Html(_owner, "/en/account/stores"));
        Assert.Contains("We are checking the new ones", await Html(_anon, Page));
        Assert.Contains("new phone on 21 December 2026", await Html(_team, Badges));
        Assert.Contains("shows again", await Act(Badges, "badge", new() { ["id"] = "1", ["keep"] = "true" }));
        Assert.Contains("Verified by Kreyol Music", await Html(_anon, Page));
        await Act(Badges, "badge", new() { ["id"] = "1", ["keep"] = "false" });
        Assert.Contains("Not verified yet", await Html(_anon, Page));
    }

    [DbFact]
    public async Task Reports_stay_private_and_a_notice_warns_visitors()
    {
        var form = new Dictionary<string, string> { ["Reason"] = "paid", ["Details"] = "I sent money and nobody answers." };
        Assert.Contains("/sign-in", (await _anon.GetAsync("/en/marketplace/1/report/new")).Location());
        Assert.Equal("/en/marketplace/1/report/new?sent=true", (await _buyer.SubmitMultipartAsync("/en/marketplace/1/report/new", form, [("Photos", "1.png", Png), ("Photos", "2.png", Png)])).Location());
        Assert.DoesNotContain("nobody answers", await Html(_anon, Page));
        Assert.DoesNotContain("nobody answers", await Html(_owner, "/en/account/stores"));
        var desk = await Html(_team, Reports);
        Assert.Contains("I paid and got nothing", desk);
        Assert.Contains("nobody answers", desk);
        Assert.Equal(2, FileLink().Matches(desk).Count);
        Assert.Contains("<strong>1</strong><span>Business reports", await Html(_team, "/admin/figures"));

        await Act(Reports, "act", new() { ["id"] = "1", ["act"] = "ask", ["text"] = "Did you send the order?", ["last"] = "1" });
        var mail = _factory.Email.Sent.Last(m => m.To == "shop@example.com");
        Assert.Contains("Did you send the order?", mail.Text);
        Assert.DoesNotContain("buyer", mail.Text, StringComparison.OrdinalIgnoreCase);

        // Without words of its own, visitors read the standard notice in their language.
        await Act(Reports, "act", new() { ["id"] = "1", ["act"] = "notice", ["text"] = "", ["last"] = "1", ["tell"] = "true" });
        Assert.Contains("Members told us about a problem", await Html(_anon, Page));
        Assert.Contains("Des membres nous ont signalé", await Html(_anon, "/fr/marketplace/1/lakay-restaurant"));
        Assert.Contains("We are looking into a problem", await Html(_anon, "/en/marketplace"));
        Assert.DoesNotContain("Lakay Restaurant", await Html(_anon, "/en")); // not promoted meanwhile
        Assert.Equal(1, MailsTo("shop@example.com", "We put a notice"));

        // A report that came in after the page was opened stays open.
        await _buyer.SubmitMultipartAsync("/en/marketplace/1/report/new", form);
        await Act(Reports, "act", new() { ["id"] = "1", ["act"] = "close", ["last"] = "1" });
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.store_report where status = 'open'"));
        await Act(Reports, "act", new() { ["id"] = "1", ["act"] = "unnotice" });
        Assert.DoesNotContain("looking into a problem", await Html(_anon, Page));
        await Act(Reports, "act", new() { ["id"] = "1", ["act"] = "suspend", ["last"] = "2" });
        Assert.Equal(HttpStatusCode.NotFound, (await _anon.GetAsync(Page)).StatusCode);
        Assert.Contains("Listing suspended", await Html(_team, Reports));
    }

    [DbFact]
    public async Task An_owner_replies_and_can_ask_once_to_check_a_review()
    {
        await Review(_buyer, Note(1, "Worst place ever."));
        await Decide("show");
        const string mine = "/en/account/stores/1/reviews";
        Assert.Contains("1 without a reply", await Html(_owner, mine));
        await _owner.SubmitFormAsync(mine, new() { ["reviewId"] = "1", ["reply"] = "We are sorry. Call us." }, mine + "?handler=reply");
        Assert.Contains("We are sorry. Call us.", await Html(_anon, Page));
        Assert.Equal(HttpStatusCode.NotFound, (await _buyer.GetAsync(mine)).StatusCode);

        await _owner.SubmitFormAsync(mine, new() { ["reviewId"] = "1", ["reason"] = "customer", ["why"] = "We were closed." }, mine + "?handler=dispute");
        Assert.Contains("Worst place ever.", await Html(_anon, Page));
        Assert.Contains("We were closed.", await Html(_team, Reviews));
        await Decide("ask");
        Assert.Equal(1, MailsTo("buyer@example.com", "Can you show us your purchase"));
        // Only the receipt is new, so the review stays on the page while the team looks.
        await Review(_buyer, Note(1, "Worst place ever."), Png);
        Assert.Contains("Worst place ever.", await Html(_anon, Page));
        await Decide("keep", receipt: true);
        Assert.Contains("Receipt checked", await Html(_anon, Page));
        Assert.Equal(1, MailsTo("shop@example.com", "stays"));
        Assert.Equal(HttpStatusCode.NotFound, (await _owner.SubmitFormAsync(mine, new() { ["reviewId"] = "1", ["reason"] = "customer" }, mine + "?handler=dispute")).StatusCode);

        Assert.Contains("Choose the rule", await Decide("remove"));
        await Decide("remove", reason: "private");
        Assert.DoesNotContain("Worst place ever.", await Html(_anon, Page));
        Assert.Contains("insults or private details", _factory.Email.Sent.Last(m => m.To == "buyer@example.com").Text);
    }

    [DbFact]
    public async Task Only_admins_with_the_business_section_decide()
    {
        await Review(_buyer, Note());
        var editor = _factory.Browser();
        await editor.AdminSignInAsync(_factory, new() { ["email"] = "editor@example.com", ["password"] = "editor-pass-1" });
        foreach (var page in new[] { Badges, Reports, Reviews }) Assert.Equal("/admin", (await editor.GetAsync(page)).Location());
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.admin_access a where not a.is_owner and fans.fn_public_trust_admin_review_decide(a.user_id, 1, (select updated_at from fans.store_review), 'show', false, null, now()) = 'not_allowed' and not exists (select from fans.fn_public_trust_admin_review_list(a.user_id, 'waiting', null, 10)) and a.user_id = (select user_id from fans.admin_access where not is_owner and not 'business' = any (sections) limit 1)"));
        Assert.Equal("waiting", await Fans.ScalarAsync("select status from fans.store_review"));
        Assert.Contains("changed since", await Act(Reviews, "decide", new() { ["id"] = "1", ["act"] = "show", ["seen"] = "2020-01-01T00:00:00Z" }));
    }

    [DbFact]
    public async Task A_members_download_and_deletion_cover_reviews_and_reports()
    {
        await Review(_buyer, Note(), Png);
        await _buyer.SubmitMultipartAsync("/en/marketplace/1/report/new", new() { ["Reason"] = "other", ["Details"] = "Wrong hours." });
        var data = await _buyer.GetStringAsync("/en/account/data");
        Assert.Contains("griot platter", data);
        Assert.Contains("Wrong hours.", data);
        await AskBadge("city", "video");
        Assert.Contains("badge_requests", await _owner.GetStringAsync("/en/account/data"));
        await _buyer.SubmitFormAsync("/en/account/delete", new() { ["ConfirmEmail"] = "buyer@example.com" });
        Assert.Equal(0L, await Fans.ScalarAsync("select (select count(*) from fans.store_review) + (select count(*) from fans.store_report) + (select count(*) from fans.store_private_file)"));
    }

    [DbFact]
    public async Task The_migration_runs_twice_and_rolls_back()
    {
        await Review(_buyer, Note());
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "KreyolMusic.slnx"))) dir = Path.GetDirectoryName(dir)!;
        Task<string> Sql(string name) => File.ReadAllTextAsync(Path.Combine(dir, "database", "fans", name));
        await Fans.ExecAsync(await Sql("038_business_trust.sql"));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.store_review"));
        await Fans.ExecAsync(await Sql("038_business_trust.down.sql"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from pg_proc where proname like '%trust%' " +
            "and proname not in ('trust_refresh', 'has_earned_trust', 'fn_public_admin_fan_trust_get', 'fn_public_admin_fan_trust_set')"));
        await _owner.GetStringAsync("/en/account/data");
        await Fans.ExecAsync("update fans.store set phone = '1234567'");
        await Fans.ExecAsync(await Sql("038_business_trust.sql"));
    }
}
