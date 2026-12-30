using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminModeratorsTests : IAsyncLifetime
{
    private const string OwnerId = "00000000-0000-0000-0000-000000000001";
    private const string EditorId = "00000000-0000-0000-0000-000000000006";
    private const string Page = "/admin/moderators";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> AdminAsync(string who)
    {
        var client = _factory.Browser();
        var r = await client.SubmitFormAsync("/admin/sign-in", new() { ["email"] = $"{who}@example.com", ["password"] = $"{who}-pass-1" });
        Assert.Equal("/admin", r.Location());
        return client;
    }

    private static async Task<string> TextAsync(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    private static async Task<string> MemberIdAsync(string email) =>
        (await Fans.ScalarAsync("select member_id from fans.member where email = @e", ("e", email)))!.ToString()!;

    private static async Task<string?> RoleAsync(string email) =>
        await Fans.ScalarAsync("select role from fans.member where email = @e", ("e", email)) as string;

    [DbFact]
    public async Task Owner_finds_a_fan_makes_them_a_moderator_and_removes_them_and_it_is_logged()
    {
        var fan = await Fans.SignUpAsync(_factory, "helper@example.com", "Hélène Fan");
        var id = await MemberIdAsync("helper@example.com");
        Assert.NotEqual(HttpStatusCode.OK, (await fan.GetAsync("/en/moderation")).StatusCode);

        var owner = await AdminAsync("owner");
        Assert.Contains("href=\"/admin/moderators\"", await TextAsync(owner, "/admin"));
        var page = await TextAsync(owner, Page);
        Assert.Contains("No moderators yet.", page);
        Assert.DoesNotContain("helper@example.com", page);
        // By name without its accent, and by email.
        Assert.Contains("Make moderator", await TextAsync(owner, Page + "?q=helene"));
        Assert.Contains("Make moderator", await TextAsync(owner, Page + "?q=HELPER%40"));
        Assert.Contains("No fan found", await TextAsync(owner, Page + "?q=nobody"));

        var r = await owner.SubmitFormAsync(Page + "?q=helene", new() { ["memberId"] = id, ["moderator"] = "true", ["q"] = "helene" }, Page);
        Assert.Equal(Page + "?q=helene", r.Location());
        Assert.Equal("moderator", await RoleAsync("helper@example.com"));
        page = await TextAsync(owner, r.Location());
        Assert.Contains("Hélène Fan is now a moderator.", page);
        Assert.Contains("Already a moderator", page);
        Assert.Contains("Current moderators (1)", page);
        // At once, without signing in again. The admin stays closed to them.
        Assert.Equal(HttpStatusCode.OK, (await fan.GetAsync("/en/moderation")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await fan.GetAsync("/admin")).StatusCode);

        // A second press changes and logs nothing.
        await owner.SubmitFormAsync(Page, new() { ["memberId"] = id, ["moderator"] = "true" });
        Assert.Contains("already a moderator.", await TextAsync(owner, Page));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.admin_log where action = 'moderator.add'"));

        r = await owner.SubmitFormAsync(Page, new() { ["memberId"] = id, ["moderator"] = "false" });
        Assert.Equal(Page, r.Location());
        Assert.Equal("fan", await RoleAsync("helper@example.com"));
        Assert.NotEqual(HttpStatusCode.OK, (await fan.GetAsync("/en/moderation")).StatusCode);
        var log = await TextAsync(owner, "/admin/log");
        Assert.Contains("moderator.remove", log);
        Assert.Contains($"Hélène Fan (member:{id})", log);
    }

    [DbFact]
    public async Task Only_owners_can_open_the_page_or_call_the_functions()
    {
        await Fans.SignUpAsync(_factory, "helper@example.com", "Helper");
        var id = await MemberIdAsync("helper@example.com");
        var editor = await AdminAsync("editor");
        Assert.DoesNotContain("href=\"/admin/moderators\"", await TextAsync(editor, "/admin"));
        Assert.Equal("/admin", (await editor.GetAsync(Page + "?q=helper")).Location());
        var r = await editor.SubmitFormAsync("/admin/profile", new() { ["memberId"] = id, ["moderator"] = "true" }, Page);
        Assert.Equal("/admin", r.Location());

        Assert.Equal("not_allowed", await Fans.ScalarAsync(
            $"select outcome from fans.fn_public_admin_moderator_set('{EditorId}', '{id}', true, now())"));
        Assert.Equal(0L, await Fans.ScalarAsync($"select count(*) from fans.fn_public_admin_moderator_search('{EditorId}', 'helper', 20)"));
        Assert.Equal("fan", await RoleAsync("helper@example.com"));
        await Fans.SetRoleAsync("helper@example.com", "moderator");
        Assert.Equal(0L, await Fans.ScalarAsync($"select count(*) from fans.fn_public_admin_moderator_list('{EditorId}')"));
        Assert.Equal(1L, await Fans.ScalarAsync($"select count(*) from fans.fn_public_admin_moderator_list('{OwnerId}')"));
    }

    [DbFact]
    public async Task Suspended_fans_cannot_be_made_moderators_but_can_be_removed()
    {
        await Fans.SignUpAsync(_factory, "helper@example.com", "Helper");
        var id = await MemberIdAsync("helper@example.com");
        await Fans.ExecAsync("update fans.member set status = 'suspended'");
        var owner = await AdminAsync("owner");
        Assert.Contains("No fan found", await TextAsync(owner, Page + "?q=helper"));
        await owner.SubmitFormAsync(Page, new() { ["memberId"] = id, ["moderator"] = "true" });
        Assert.Contains("no longer active", await TextAsync(owner, Page));
        Assert.Equal("fan", await RoleAsync("helper@example.com"));

        await Fans.SetRoleAsync("helper@example.com", "moderator");
        Assert.Contains("Suspended", await TextAsync(owner, Page));
        await owner.SubmitFormAsync(Page, new() { ["memberId"] = id, ["moderator"] = "false" });
        Assert.Equal("fan", await RoleAsync("helper@example.com"));
    }
}
