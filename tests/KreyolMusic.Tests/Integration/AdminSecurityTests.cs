using System.Net;
using System.Text.RegularExpressions;

namespace KreyolMusic.Tests.Integration;

public sealed partial class AdminSecurityTests : IAsyncLifetime
{
    private const string EditorId = "00000000-0000-0000-0000-000000000006";
    private const string NewPassword = "yon bon modpas long";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static Dictionary<string, string> Login(string who) => new() { ["email"] = $"{who}@example.com", ["password"] = $"{who}-pass-1" };

    private async Task<HttpClient> SignInAsync(string who)
    {
        var client = _factory.Browser();
        Assert.Equal("/admin", (await client.AdminSignInAsync(_factory, Login(who))).Location());
        return client;
    }

    private static async Task<string> TextAsync(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    private static async Task AssertSignedOutAsync(HttpClient c) =>
        Assert.Contains("/admin/sign-in", (await c.GetAsync("/admin")).Location());

    private static Task<object?> CountAsync(string what) => Fans.ScalarAsync($"select count(*)::int from {what}");

    /// <summary>The link in the last email with this subject. A reset email is sent after the page answers, so wait for it.</summary>
    private async Task<string> LinkAsync(string to, string subject)
    {
        for (var i = 0; i < 50; i++)
        {
            lock (_factory.Email.Sent)
                if (_factory.Email.Sent.LastOrDefault(m => m.To == to && m.Subject.Contains(subject)) is { } mail)
                    return new Uri(EmailedLink().Match(mail.Text).Value).PathAndQuery;
            await Task.Delay(100);
        }
        throw new Xunit.Sdk.XunitException($"No email to {to} about '{subject}'.");
    }

    [DbFact]
    public async Task The_password_alone_opens_nothing()
    {
        var client = _factory.Browser();
        var r = await client.SubmitFormAsync("/admin/sign-in", Login("owner"));
        Assert.Equal("/admin/two-factor/set-up?returnUrl=%2Fadmin", r.Location());
        await AssertSignedOutAsync(client);
        r = await client.SubmitFormAsync(r.Location(), new() { ["code"] = "000000" });
        Assert.Contains("That code didn&#x27;t work.", (await r.Content.ReadAsStringAsync()).Replace("didn't", "didn&#x27;t"));
        await AssertSignedOutAsync(client);

        await SignInAsync("owner");
        Assert.Contains(_factory.Email.Sent, m => m.To == "owner@example.com" && m.Subject.Contains("Two-factor sign-in is set up"));
        // Now that an app is set up, the password can't be used to set up another one.
        r = await client.SubmitFormAsync("/admin/sign-in", Login("owner"));
        Assert.Equal("/admin/sign-in/code?returnUrl=%2Fadmin", r.Location());
        Assert.Equal("/admin/sign-in", (await client.GetAsync("/admin/two-factor/set-up")).Location());
        await AssertSignedOutAsync(client);
        Assert.Equal("/admin/sign-in", (await _factory.Browser().GetAsync("/admin/sign-in/code")).Location());
        Assert.DoesNotContain("otpauth", (string)(await Fans.ScalarAsync("select totp_secret from fans.admin_security"))!);
    }

    [DbFact]
    public async Task A_code_works_once_and_five_wrong_ones_lock_the_account()
    {
        await SignInAsync("owner");
        var client = _factory.Browser();
        var url = (await client.SubmitFormAsync("/admin/sign-in", Login("owner"))).Location();
        // The code that set it up was used already; the next one is fine.
        var used = await client.SubmitFormAsync(url, new() { ["code"] = AdminSignIn.Code(_factory, "owner@example.com") });
        Assert.Contains("work. Wait for the next one", await used.Content.ReadAsStringAsync());
        Assert.Equal("/admin", (await client.SubmitFormAsync(url, new() { ["code"] = AdminSignIn.Code(_factory, "owner@example.com", 1) })).Location());

        client = _factory.Browser();
        url = (await client.SubmitFormAsync("/admin/sign-in", Login("owner"))).Location();
        _factory.Time.Advance(TimeSpan.FromMinutes(2));
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.SubmitFormAsync(url, new() { ["code"] = AdminSignIn.Code(_factory, "owner@example.com", 50) })).StatusCode);
        var locked = await client.SubmitFormAsync(url, new() { ["code"] = AdminSignIn.Code(_factory, "owner@example.com") });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        _factory.Time.Advance(TimeSpan.FromMinutes(16));
        await SignInAsync("owner");
    }

    [DbFact]
    public async Task A_recovery_code_signs_in_once_and_a_new_phone_replaces_the_old_one()
    {
        var first = _factory.Browser();
        var url = (await first.SubmitFormAsync("/admin/sign-in", Login("owner"))).Location();
        var (_, codes) = await first.SetUpPhoneAsync(_factory, "owner@example.com", url);
        var oldPhone = AdminSignIn.Code(_factory, "owner@example.com", 1);

        var client = _factory.Browser();
        url = (await client.SubmitFormAsync("/admin/sign-in", Login("owner"))).Location();
        Assert.Equal("/admin/two-factor", (await client.SubmitFormAsync(url, new() { ["code"] = codes[0].ToLowerInvariant() })).Location());
        Assert.Contains("<strong>9</strong> recovery codes left", await TextAsync(client, "/admin/two-factor"));

        var again = await client.SubmitFormAsync("/admin/two-factor", new() { ["code"] = codes[0] });
        Assert.Contains("work. A code works once", await again.Content.ReadAsStringAsync());
        // Without a code the set-up page stays closed, even signed in.
        Assert.Equal("/admin/sign-in", (await client.GetAsync("/admin/two-factor/set-up")).Location());
        Assert.Equal("/admin/two-factor/set-up", (await client.SubmitFormAsync("/admin/two-factor", new() { ["code"] = codes[1] })).Location());
        await client.SetUpPhoneAsync(_factory, "owner@example.com", "/admin/two-factor/set-up");

        await TextAsync(client, "/admin");
        await AssertSignedOutAsync(first);
        url = (await first.SubmitFormAsync("/admin/sign-in", Login("owner"))).Location();
        foreach (var old in new[] { oldPhone, codes[2] })
            Assert.Equal(HttpStatusCode.OK, (await first.SubmitFormAsync(url, new() { ["code"] = old })).StatusCode);
    }

    [DbFact]
    public async Task Owners_reset_the_two_factor_of_someone_who_lost_their_phone()
    {
        var owner = await SignInAsync("owner");
        var editor = await SignInAsync("editor");
        Assert.Contains("Lost their phone", await TextAsync(owner, "/admin/admins?change=" + EditorId));
        await owner.SubmitFormAsync("/admin/admins", new() { ["userId"] = EditorId }, "/admin/admins?handler=resetTwoFactor");
        Assert.Contains("Two-factor not set up yet", await TextAsync(owner, "/admin/admins"));
        await AssertSignedOutAsync(editor);
        Assert.Equal("/admin/two-factor/set-up?returnUrl=%2Fadmin", (await editor.SubmitFormAsync("/admin/sign-in", Login("editor"))).Location());

        // The database refuses an admin who isn't an owner, and an owner's own.
        Assert.Equal("not_allowed", await Fans.ScalarAsync($"select fans.fn_public_admin_totp_reset('{EditorId}', '00000000-0000-0000-0000-000000000001')"));
        Assert.Equal("not_allowed", await Fans.ScalarAsync("select fans.fn_public_admin_totp_reset('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000001')"));
    }

    [DbFact]
    public async Task Forgot_password_answers_the_same_for_everyone_and_emails_admins_only()
    {
        var answers = new HashSet<string>();
        foreach (var email in new[] { "joel@example.com", "nobody@example.com", "not an email", "EDITOR@example.com" })
        {
            var r = await _factory.Browser().SubmitFormAsync("/admin/forgot-password", new() { ["email"] = email });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            answers.Add(await r.Content.ReadAsStringAsync());
        }
        Assert.Single(answers);
        await LinkAsync("editor@example.com", "Choose a new");
        Assert.Single(_factory.Email.Sent);

        for (var i = 0; i < 4; i++) await _factory.Browser().SubmitFormAsync("/admin/forgot-password", new() { ["email"] = "editor@example.com" });
        await Task.Delay(1000);
        Assert.Equal(3, await CountAsync("fans.admin_link"));
    }

    [DbFact]
    public async Task A_reset_link_changes_the_password_once_and_ends_every_session()
    {
        var editor = await SignInAsync("editor");
        await Fans.ExecAsync($"insert into auth.sessions (user_id) values ('{EditorId}'), ('00000000-0000-0000-0000-000000000001')");
        var browser = _factory.Browser();
        await browser.SubmitFormAsync("/admin/forgot-password", new() { ["email"] = "editor@example.com" });
        var link = await LinkAsync("editor@example.com", "Choose a new");
        var page = await browser.GetAsync(link);
        Assert.Equal("no-referrer", page.Headers.GetValues("Referrer-Policy").Single());

        var token = link.Split("token=")[1];
        var r = await browser.SubmitFormAsync(link, new() { ["token"] = token, ["password"] = "short", ["again"] = "short" }, "/admin/reset-password");
        Assert.Contains("Use at least 12 characters.", await r.Content.ReadAsStringAsync());
        r = await browser.SubmitFormAsync(link, new() { ["token"] = token, ["password"] = NewPassword, ["again"] = NewPassword }, "/admin/reset-password");
        Assert.Equal("/admin/sign-in", r.Location());
        Assert.Contains("Your new password is saved.", await TextAsync(browser, "/admin/sign-in"));

        var hash = (string)(await Fans.ScalarAsync($"select encrypted_password from auth.users where id = '{EditorId}'"))!;
        Assert.StartsWith("$2a$10$", hash);
        Assert.True(BCrypt.Net.BCrypt.Verify(NewPassword, hash));
        Assert.Equal(1, await CountAsync("auth.sessions"));
        await AssertSignedOutAsync(editor);
        Assert.Contains("This link no longer works", await TextAsync(browser, link));
        Assert.Contains(_factory.Email.Sent, m => m.Subject.Contains("password was changed"));
        // The reset does not remove the second step.
        Assert.Equal("/admin/sign-in/code?returnUrl=%2Fadmin", (await browser.SubmitFormAsync("/admin/sign-in", Login("editor"))).Location());
    }

    [DbFact]
    public async Task Reset_links_expire()
    {
        await _factory.Browser().SubmitFormAsync("/admin/forgot-password", new() { ["email"] = "editor@example.com" });
        var link = await LinkAsync("editor@example.com", "Choose a new");
        Assert.Contains("type=\"password\"", await TextAsync(_factory.Browser(), link));
        _factory.Time.Advance(TimeSpan.FromMinutes(31));
        Assert.Contains("This link no longer works", await TextAsync(_factory.Browser(), link));
    }

    private Task<HttpResponseMessage> InviteAsync(HttpClient owner, string email, string name = "Nadège") =>
        owner.SubmitFormAsync("/admin/admins", new() { ["name"] = name, ["email"] = email, ["sections"] = "events" }, "/admin/admins?handler=invite");

    [DbFact]
    public async Task An_invited_person_gets_an_account_with_the_chosen_sections()
    {
        var owner = await SignInAsync("owner");
        Assert.Equal("/admin/admins", (await InviteAsync(owner, "Nadege@Example.com")).Location());
        Assert.Contains("nadege@example.com", await TextAsync(owner, "/admin/admins"));
        var link = await LinkAsync("nadege@example.com", "invited");
        var browser = _factory.Browser();
        var fields = new Dictionary<string, string> { ["token"] = link.Split("token=")[1], ["name"] = "Nadège B", ["password"] = NewPassword, ["again"] = NewPassword };
        Assert.Equal("/admin/sign-in", (await browser.SubmitFormAsync(link, fields, "/admin/invitation")).Location());
        Assert.Contains("This invitation no longer works", await TextAsync(browser, link));

        var id = (Guid)(await Fans.ScalarAsync("select id from auth.users where email = 'nadege@example.com' and email_confirmed_at is not null"))!;
        Assert.Equal("admin", await Fans.ScalarAsync($"select role from public.tprofile where id = '{id}' and display_name = 'Nadège B'"));
        Assert.Equal(1, await CountAsync($"auth.identities where user_id = '{id}' and provider = 'email' and provider_id = '{id}'"));

        _factory.Passwords.Accounts["nadege@example.com"] = ("nadege-pass-1", id);
        var nadege = await SignInAsync("nadege");
        Assert.Equal(HttpStatusCode.OK, (await nadege.GetAsync("/admin/events")).StatusCode);
        Assert.Equal("/admin", (await nadege.GetAsync("/admin/admins")).Location());
        Assert.DoesNotContain("Waiting for an answer", await TextAsync(owner, "/admin/admins"));
    }

    [DbFact]
    public async Task Someone_with_an_account_keeps_it_unless_their_email_was_never_confirmed()
    {
        var owner = await SignInAsync("owner");
        await Fans.ExecAsync("update auth.users set encrypted_password = 'theirs', email_confirmed_at = now() where email = 'joel@example.com'");
        await InviteAsync(owner, "joel@example.com");
        var link = await LinkAsync("joel@example.com", "invited");
        var token = link.Split("token=")[1];

        // Somebody could have opened the account with this address and never confirmed it: their password must not become an admin's.
        await Fans.ExecAsync("update auth.users set email_confirmed_at = null where email = 'joel@example.com'");
        Assert.Contains("type=\"password\"", await TextAsync(_factory.Browser(), link));
        Assert.Null(await Fans.ScalarAsync("select user_id from fans.fn_public_admin_invite_accept(sha256(convert_to(@t, 'UTF8')), null, null, @n)",
            ("t", token), ("n", _factory.Time.GetUtcNow())));
        await Fans.ExecAsync("update auth.users set email_confirmed_at = now() where email = 'joel@example.com'");

        Assert.Contains("already has a Kreyol Music account", await TextAsync(_factory.Browser(), link));
        Assert.Equal("/admin/sign-in", (await _factory.Browser().SubmitFormAsync(link, new() { ["token"] = token }, "/admin/invitation")).Location());
        Assert.Equal("theirs", await Fans.ScalarAsync("select encrypted_password from auth.users where email = 'joel@example.com'"));
        var joel = await SignInAsync("joel");
        Assert.Equal(HttpStatusCode.OK, (await joel.GetAsync("/admin/events")).StatusCode);

        var twice = await InviteAsync(owner, "joel@example.com");
        Assert.Contains("joel@example.com is already an admin.", await twice.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Invitations_can_be_cancelled_replaced_and_only_come_from_owners()
    {
        var owner = await SignInAsync("owner");
        await InviteAsync(owner, "a@example.com");
        var first = await LinkAsync("a@example.com", "invited");
        await InviteAsync(owner, "a@example.com");
        var second = await LinkAsync("a@example.com", "invited");
        Assert.NotEqual(first, second);
        Assert.Contains("no longer works", await TextAsync(_factory.Browser(), first));
        Assert.Contains("type=\"password\"", await TextAsync(_factory.Browser(), second));

        // An owner who is no longer one takes their invitations with them.
        await Fans.ExecAsync("update fans.admin_access set is_owner = false");
        Assert.Contains("no longer works", await TextAsync(_factory.Browser(), second));
        await Fans.ExecAsync("update fans.admin_access set is_owner = true where user_id = '00000000-0000-0000-0000-000000000001'");

        var id = (long)(await Fans.ScalarAsync("select link_id from fans.admin_link where kind = 'invite'"))!;
        await owner.SubmitFormAsync("/admin/admins", new() { ["linkId"] = id.ToString() }, "/admin/admins?handler=cancel");
        Assert.Contains("no longer works", await TextAsync(_factory.Browser(), second));

        var editor = await SignInAsync("editor");
        await editor.SubmitFormAsync("/admin/two-factor", new() { ["name"] = "B", ["email"] = "b@example.com", ["sections"] = "events" }, "/admin/admins?handler=invite");
        Assert.Equal(0, await CountAsync("fans.admin_link where email = 'b@example.com'"));

        _factory.Email.Refuse = true;
        Assert.Contains("could not be sent", await (await InviteAsync(owner, "c@example.com")).Content.ReadAsStringAsync());
        Assert.Contains("Send again", await TextAsync(owner, "/admin/admins"));
    }

    /// <summary>Opens a link from an email in a browser that is signed in to the admin, then sends the page's form. Browsers keep the
    /// admin's cookie back when the click comes from another site, such as a webmail, and send it with the form.</summary>
    private async Task<HttpResponseMessage> SendFromEmailAsync(string link, Dictionary<string, string> fields)
    {
        var signIn = await _factory.Browser().AdminSignInAsync(_factory, Login("owner"));
        var session = signIn.Headers.GetValues("Set-Cookie").Last(c => c.StartsWith("km_admin=", StringComparison.Ordinal)).Split(';')[0];
        using var client = _factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });
        var page = await client.GetAsync(link);
        var cookies = page.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]).Append(session);
        var token = Regex.Match(await page.Content.ReadAsStringAsync(), "__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var post = new HttpRequestMessage(HttpMethod.Post, link.Split('?')[0])
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token }),
        };
        post.Headers.Add("Cookie", string.Join("; ", cookies));
        return await client.SendAsync(post);
    }

    [DbFact]
    public async Task Emailed_links_work_in_a_browser_signed_in_to_the_admin()
    {
        await InviteAsync(await SignInAsync("owner"), "nadege@example.com");
        var link = await LinkAsync("nadege@example.com", "invited");
        var r = await SendFromEmailAsync(link, new() { ["token"] = link.Split("token=")[1], ["name"] = "Nadège", ["password"] = NewPassword, ["again"] = NewPassword });
        Assert.Equal("/admin/sign-in", r.Location());
        // The owner's session ends, so the next page is the new admin's sign-in and not the owner's admin.
        Assert.Contains(r.Headers.GetValues("Set-Cookie"), c => c.StartsWith("km_admin=;", StringComparison.Ordinal));
        Assert.Equal(1, await CountAsync("auth.users where email = 'nadege@example.com'"));

        await _factory.Browser().SubmitFormAsync("/admin/forgot-password", new() { ["email"] = "editor@example.com" });
        link = await LinkAsync("editor@example.com", "Choose a new");
        r = await SendFromEmailAsync(link, new() { ["token"] = link.Split("token=")[1], ["password"] = NewPassword, ["again"] = NewPassword });
        Assert.Equal("/admin/sign-in", r.Location());
        Assert.Equal(HttpStatusCode.Redirect, (await SendFromEmailAsync("/admin/sign-in", Login("editor"))).StatusCode);
    }

    [DbFact]
    public async Task Open_admin_forms_still_refuse_a_post_without_their_token()
    {
        var r = await _factory.Browser().PostAsync("/admin/sign-in", new FormUrlEncodedContent(Login("owner")));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex EmailedLink();
}
