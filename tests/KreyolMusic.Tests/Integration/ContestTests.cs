using System.Net;
using System.Text.RegularExpressions;
using KreyolMusic.Core.Fans;
using KreyolMusic.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace KreyolMusic.Tests.Integration;

public sealed class ContestTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> AdminAsync(string who = "owner")
    {
        var client = _factory.Browser();
        var r = await client.AdminSignInAsync(_factory, new() { ["email"] = $"{who}@example.com", ["password"] = $"{who}-pass-1" });
        Assert.Equal("/admin", r.Location());
        return client;
    }

    private static async Task<string> TextAsync(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    // The clock starts on 21 December 2026, 7 am in Montréal.
    private static Dictionary<string, string> Form(string shirts = "1") => new()
    {
        ["TitleEn"] = "Win a Kreyol Music T-shirt", ["TitleFr"] = "Gagnez un t-shirt Kreyol Music", ["Sponsor"] = "Kreyol Music, 1 rue Test, Montréal",
        ["Opens"] = "2026-12-21T06:00", ["Closes"] = "2026-12-31T23:59", ["Countries"] = "CA",
        ["Prizes[0].NameEn"] = "T-shirt", ["Prizes[0].NameFr"] = "Un t-shirt", ["Prizes[0].Kind"] = "product", ["Prizes[0].Quantity"] = shirts,
        ["Prizes[0].Value"] = "30", ["Prizes[0].NeedsSize"] = "true", ["Prizes[0].PartnerName"] = "Boutik Lakay",
        ["Prizes[0].PartnerUrl"] = "https://boutik.example.com", ["Prizes[0].PartnerShips"] = "true",
    };

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Green);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>Creates and publishes a contest; returns its admin address.</summary>
    private static async Task<string> PublishAsync(HttpClient owner, Dictionary<string, string>? form = null)
    {
        var url = (await owner.SubmitMultipartAsync("/admin/contests/new", form ?? Form())).Location();
        Assert.Matches("^/admin/contests/[0-9]+$", url);
        var version = Regex.Match(await TextAsync(owner, url), "name=\"version\" value=\"([^\"]+)\"").Groups[1].Value;
        await owner.SubmitFormAsync(url, new() { ["version"] = version, ["read"] = "true" }, url + "?handler=publish");
        Assert.Contains("Published.", await TextAsync(owner, url));
        return url;
    }

    private static string Public(string adminUrl) => $"/en/contests/{adminUrl.Split('/')[^1]}/win-a-kreyol-music-t-shirt";

    private static Task<HttpResponseMessage> EnterAsync(HttpClient fan, string page, string country = "CA", bool rules = true) =>
        fan.SubmitFormAsync(page, new() { ["country"] = country, ["adult"] = "true", ["rules"] = rules ? "true" : "false" },
            page[..page.LastIndexOf('/')] + "/enter");

    private static async Task<long> CountAsync(string sql) => Convert.ToInt64(await Fans.ScalarAsync(sql));

    [DbFact]
    public async Task Owner_writes_a_contest_with_a_partner_reads_the_rules_and_publishes_it()
    {
        var owner = await AdminAsync();
        Assert.Contains("href=\"/admin/contests\"", await TextAsync(owner, "/admin"));
        var form = Form();
        var r = await owner.SubmitMultipartAsync("/admin/contests/new", form, [("Prizes[0].Logo", "logo.png", Png(900, 300)), ("Image", "photo.png", Png(1600, 900))]);
        var url = r.Location();
        var page = await TextAsync(owner, url);
        Assert.Contains("Offered by Boutik Lakay, who sends it to the winner.", page);
        Assert.Contains("we give it the winner's name, address and size", page);
        Assert.Contains("Offert par Boutik Lakay, qui l’envoie à la personne gagnante.", page);
        Assert.Contains("31 December 2026, 11:59 PM (Montréal time)", page);
        Assert.Contains("# ", ContestText.Rules((await _factory.Services.GetRequiredService<IContestStore>().AdminListAsync(Guid.Parse("00000000-0000-0000-0000-000000000001")))[0], "en"));
        Assert.Equal("image/png", (await owner.GetAsync(url + "?handler=picture&text=fr&shape=square")).Content.Headers.ContentType?.MediaType);

        // Nobody sees a draft.
        var visitor = _factory.Browser();
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Public(url))).StatusCode);
        Assert.DoesNotContain("T-shirt", await TextAsync(visitor, "/en/contests"));

        // The rules must be read, and be the ones on the page.
        var version = Regex.Match(page, "name=\"version\" value=\"([^\"]+)\"").Groups[1].Value;
        await owner.SubmitFormAsync(url, new() { ["version"] = version }, url + "?handler=publish");
        Assert.Contains("Not published: read the rules", await TextAsync(owner, url));
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        var logo = Regex.Match(await TextAsync(owner, url + "/edit"), "name=\"Prizes\\[0\\].PartnerLogo\" value=\"([^\"]+)\"").Groups[1].Value;
        form["Prizes[0].Value"] = "35,50";
        form["Prizes[0].PartnerLogo"] = logo;
        Assert.Equal(url, (await owner.SubmitMultipartAsync(url + "/edit", form)).Location());
        await owner.SubmitFormAsync(url, new() { ["version"] = version, ["read"] = "true" }, url + "?handler=publish");
        Assert.Contains("the contest changed", page = await TextAsync(owner, url));
        version = Regex.Match(page, "name=\"version\" value=\"([^\"]+)\"").Groups[1].Value;
        await owner.SubmitFormAsync(url, new() { ["version"] = version, ["read"] = "true" }, url + "?handler=publish");

        var shown = await TextAsync(visitor, Public(url));
        Assert.Contains("US$35.50", shown);
        Assert.Contains("href=\"https://boutik.example.com\"", shown);
        Assert.Contains("Sign in to enter", shown);
        var src = Regex.Match(shown, "/contests/images/[0-9a-f]{32}").Value;
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(src)).StatusCode);
        Assert.Contains("Win a Kreyol Music T-shirt", await TextAsync(visitor, "/en/contests"));
        Assert.Contains("Aucun achat requis", await TextAsync(visitor, "/ht/contests/" + url.Split('/')[^1] + "/rules"));
        foreach (var shape in new[] { "fr-square", "en-wide" })
        {
            var png = await visitor.GetAsync($"/contests/{url.Split('/')[^1]}/{shape}.png");
            using var bitmap = SKBitmap.Decode(await png.Content.ReadAsByteArrayAsync());
            Assert.Equal(shape.EndsWith("square") ? (1080, 1080) : (1200, 630), (bitmap.Width, bitmap.Height));
        }
        // Published: it can't be edited.
        Assert.Equal(url, (await owner.GetAsync(url + "/edit")).Location());
        Assert.Contains("contest.publish", await TextAsync(owner, "/admin/log"));
    }

    [DbFact]
    public async Task Extra_rules_are_kept_and_shown_with_the_others()
    {
        var owner = await AdminAsync();
        var form = Form();
        // The most the box takes, with the line breaks browsers send.
        form["ExtraRulesEn"] = "One prize per household.\r\n" + new string('a', 2975);
        form["ExtraRulesFr"] = "Un seul prix par foyer.";
        var url = (await owner.SubmitMultipartAsync("/admin/contests/new", form)).Location();
        Assert.Contains("One prize per household.", await TextAsync(owner, url));
        var edit = await TextAsync(owner, url + "/edit");
        Assert.Contains("One prize per household.\n", edit);
        Assert.Contains(">Un seul prix par foyer.</textarea>", edit);
        // Changed, then emptied.
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        (form["ExtraRulesEn"], form["ExtraRulesFr"]) = ("", " ");
        await owner.SubmitMultipartAsync(url + "/edit", form);
        Assert.DoesNotContain("Extra rules", await TextAsync(owner, url));

        (form["ExtraRulesEn"], form["ExtraRulesFr"]) = ("<b>One</b> prize per household.", "Un seul prix par foyer.");
        url = await PublishAsync(owner, form);
        var visitor = _factory.Browser();
        var page = "/contests/" + url.Split('/')[^1] + "/rules";
        Assert.Contains("&lt;b&gt;One&lt;/b&gt; prize per household.", await (await visitor.GetAsync("/en" + page)).Content.ReadAsStringAsync());
        Assert.Contains("Un seul prix par foyer.", await TextAsync(visitor, "/fr" + page));
    }

    [DbFact]
    public async Task A_form_with_something_missing_is_not_saved_and_keeps_what_was_typed()
    {
        var owner = await AdminAsync();
        foreach (var (field, value, expected) in new[]
        {
            ("TitleFr", "", "in English and in French"), ("Prizes[0].Value", "", "write its value"), ("Closes", "2026-12-20T10:00", "close after it opens"),
            ("Prizes[0].PartnerName", "", "write the partner's name"), ("Prizes[0].PartnerUrl", "http://boutik.example.com", "https://"),
            ("Countries", "BR", "at least one country"), ("ExtraRulesEn", "One prize per household.", "extra rules in English and in French"),
        })
        {
            var form = Form();
            form[field] = value;
            var html = WebUtility.HtmlDecode(await (await owner.SubmitMultipartAsync("/admin/contests/new", form)).Content.ReadAsStringAsync());
            Assert.Contains(expected, html);
            Assert.Contains("value=\"Win a Kreyol Music T-shirt\"", html);
        }
        var notPicture = await owner.SubmitMultipartAsync("/admin/contests/new", Form(), ("Image", "photo.png", "not a picture"u8.ToArray()));
        Assert.Contains("must be a JPEG", await notPicture.Content.ReadAsStringAsync());
        Assert.Equal(0, await CountAsync("select count(*) from fans.contest"));
    }

    [DbFact]
    public async Task Fans_enter_once_with_the_rules_accepted_and_the_team_cannot()
    {
        var owner = await AdminAsync();
        var url = await PublishAsync(owner);
        var page = Public(url);
        var fan = await Fans.SignUpAsync(_factory, "ana@example.com", "Ana");
        await EnterAsync(fan, page, rules: false);
        Assert.Contains("check both boxes", await TextAsync(fan, page));
        await EnterAsync(fan, page, country: "BR");
        Assert.Equal(0, await CountAsync("select count(*) from fans.contest_entry"));

        Assert.Equal(page + "#enter", (await EnterAsync(fan, page)).Location());
        Assert.Contains("You are in. Good luck!", await TextAsync(fan, page));
        var entered = await TextAsync(fan, page);
        Assert.Contains("https://www.instagram.com/kreyolmusic", entered);
        Assert.Contains("Following is optional and does not change your chances.", entered);
        await fan.SubmitFormAsync("/en/account", new() { ["country"] = "CA", ["adult"] = "true", ["rules"] = "true" }, page[..page.LastIndexOf('/')] + "/enter");
        Assert.Equal(1, await CountAsync("select count(*) from fans.contest_entry"));
        Assert.Contains("Win a Kreyol Music T-shirt", await TextAsync(fan, "/en/account/data"));

        var moderator = await Fans.SignUpAsync(_factory, "mod@example.com", "Mod");
        await Fans.SetRoleAsync("mod@example.com", "moderator");
        await EnterAsync(moderator, page);
        Assert.Contains("team can’t enter", await TextAsync(moderator, page));

        // With an entry, the contest can't go back to a draft, only be cancelled.
        await owner.SubmitFormAsync(url, new(), url + "?handler=draft");
        Assert.Contains("can only be cancelled", await TextAsync(owner, url));
        await owner.SubmitFormAsync(url, new(), url + "?handler=cancel");
        Assert.Contains("This contest was cancelled.", await TextAsync(fan, page));
    }

    [DbFact]
    public async Task The_draw_happens_once_winners_answer_and_get_their_prize()
    {
        var owner = await AdminAsync();
        var url = await PublishAsync(owner);
        var page = Public(url);
        var fans = new Dictionary<string, HttpClient>();
        foreach (var name in new[] { "ana", "ben", "cia" })
        {
            fans[name + "@example.com"] = await Fans.SignUpAsync(_factory, name + "@example.com", name);
            await EnterAsync(fans[name + "@example.com"], page);
        }
        // Suspended after entering: never drawn.
        var out1 = await Fans.SignUpAsync(_factory, "out@example.com", "Out");
        await EnterAsync(out1, page);
        await Fans.ExecAsync("update fans.member set status = 'suspended' where email = 'out@example.com'");

        async Task<int> DrawAsync()
        {
            using var scope = _factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ContestEmails>().DrawDueAsync();
        }
        Assert.Equal(0, await DrawAsync());
        _factory.Time.SetUtcNow(new DateTimeOffset(2027, 1, 1, 5, 0, 0, TimeSpan.Zero)); // midnight in Montréal
        Assert.Equal(1, await DrawAsync());
        Assert.Equal(0, await DrawAsync());
        Assert.Contains(_factory.Email.Sent, m => m.Subject == "Contest drawn: Win a Kreyol Music T-shirt");
        Assert.Equal(1, await CountAsync("select count(*) from fans.contest_winner"));
        Assert.Equal(3, await CountAsync("select entries_drawn from fans.contest"));

        async Task<string> WinnerAsync() => (string)(await Fans.ScalarAsync(
            "select m.email::text from fans.contest_winner w join fans.member m using (member_id) where w.status <> 'replaced'"))!;
        async Task<string> WinnerIdAsync() => (await Fans.ScalarAsync("select winner_id from fans.contest_winner where status <> 'replaced'"))!.ToString()!;

        // The fan learns nothing before the owner sends the email.
        var first = await WinnerAsync();
        Assert.DoesNotContain("Open my prize", await TextAsync(fans[first], page));
        owner = await AdminAsync();
        Assert.Contains("Email 1 winner", await TextAsync(owner, url));
        _factory.Email.Refuse = true;
        await owner.SubmitFormAsync(url, new(), url + "?handler=notify");
        Assert.Contains("Not sent: 1", await TextAsync(owner, url));
        _factory.Email.Refuse = false;
        await owner.SubmitFormAsync(url, new(), url + "?handler=notify");
        await owner.SubmitFormAsync(url, new(), url + "?handler=notify");
        var mail = Assert.Single(_factory.Email.Sent, m => m.To == first && m.Subject.StartsWith("You were drawn"));
        var claim = Regex.Match(mail.Text, "/en/account/prizes/[0-9a-f]{32}").Value;

        // Someone else can't open it, nor the owner replace a winner who still has time.
        var other = fans.Keys.First(e => e != first);
        Assert.Equal(HttpStatusCode.NotFound, (await fans[other].GetAsync(claim)).StatusCode);
        await owner.SubmitFormAsync(url, new() { ["winner"] = await WinnerIdAsync() }, url + "?handler=replace");
        Assert.Equal(first, await WinnerAsync());

        // A missing size doesn't use the try; a wrong answer does.
        Assert.Contains("Boutik Lakay sends this prize", await TextAsync(fans[first], claim));
        var answer = new Dictionary<string, string> { ["Answer"] = "1", ["FullName"] = "Ana Test", ["Address"] = "1 rue Test, Montréal" };
        Assert.Contains("Your try was not used", await (await fans[first].SubmitFormAsync(claim, answer)).Content.ReadAsStringAsync());
        answer["Size"] = "M";
        await fans[first].SubmitFormAsync(claim, answer);
        Assert.Contains("The answer was not right", await TextAsync(fans[first], claim));
        Assert.Equal(0, await CountAsync("select count(*) from fans.contest_delivery"));

        // A second winner lets the time run out, a third claims.
        await owner.SubmitFormAsync(url, new() { ["winner"] = await WinnerIdAsync() }, url + "?handler=replace");
        var second = await WinnerAsync();
        Assert.NotEqual(first, second);
        await owner.SubmitFormAsync(url, new(), url + "?handler=notify");
        _factory.Time.Advance(TimeSpan.FromDays(10));
        owner = await AdminAsync();
        Assert.Contains("No answer in time", await TextAsync(owner, url));
        await owner.SubmitFormAsync(url, new() { ["winner"] = await WinnerIdAsync() }, url + "?handler=replace");
        var third = await WinnerAsync();
        Assert.DoesNotContain(third, new[] { first, second, "out@example.com" });
        await owner.SubmitFormAsync(url, new(), url + "?handler=notify");
        claim = $"/en/account/prizes/{Guid.Parse(await WinnerIdAsync()):N}";
        answer["Answer"] = (await Fans.ScalarAsync("select answer from fans.contest_winner where status = 'notified'"))!.ToString()!;
        answer["ShowName"] = "true";
        await fans[third].SubmitFormAsync(claim, answer);
        Assert.Contains("Right answer!", await TextAsync(fans[third], claim));
        Assert.Contains("My prizes", await TextAsync(fans[third], "/en/account"));
        Assert.Contains("1 rue Test, Montréal", await TextAsync(owner, url));
        Assert.Contains($"<strong>{third.Split('@')[0]}</strong>", await TextAsync(_factory.Browser(), page));

        // Sent: the address goes. Nobody is left to draw.
        await owner.SubmitFormAsync(url, new() { ["winner"] = await WinnerIdAsync() }, url + "?handler=sent");
        Assert.Equal(0, await CountAsync("select count(*) from fans.contest_delivery"));
        Assert.DoesNotContain("1 rue Test, Montréal", (await TextAsync(owner, url)).Split("Rules")[0]);
        Assert.Contains("contest.draw", await TextAsync(owner, "/admin/log"));
    }

    [DbFact]
    public async Task Only_owners_manage_contests()
    {
        var url = await PublishAsync(await AdminAsync());
        var editor = await AdminAsync("editor");
        foreach (var page in new[] { "/admin/contests", "/admin/contests/new", url })
            Assert.Equal("/admin", (await editor.GetAsync(page)).Location());
        Assert.Equal(HttpStatusCode.Redirect, (await _factory.Browser().GetAsync(url)).StatusCode);
        var store = _factory.Services.GetRequiredService<IContestStore>();
        var editorId = Guid.Parse("00000000-0000-0000-0000-000000000006");
        Assert.Empty(await store.AdminListAsync(editorId));
        Assert.Empty(await store.WinnersAsync(editorId, 1));
        Assert.Null(await store.AddImageAsync(editorId, Png(1, 1), "image/png", DateTimeOffset.UtcNow));
    }

    [DbFact]
    public async Task Pages_open_in_every_language()
    {
        var url = await PublishAsync(await AdminAsync());
        var visitor = _factory.Browser();
        foreach (var lang in new[] { "en", "ht", "fr", "es", "pt", "zh", "ja" })
        {
            Assert.DoesNotContain("contests.", Regex.Replace(await TextAsync(visitor, $"/{lang}/contests"), "\\S+(css|js)\\S*", ""));
            var slug = lang is "fr" or "ht" ? "gagnez-un-t-shirt-kreyol-music" : "win-a-kreyol-music-t-shirt";
            Assert.Contains("Boutik Lakay", await TextAsync(visitor, $"/{lang}/contests/{url.Split('/')[^1]}/{slug}"));
        }
    }
}
