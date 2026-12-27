using System.Net;
using System.Text.Json;

namespace KreyolMusic.Tests.Integration;

public sealed class PrivacyTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _fan = null!;
    private HttpClient _other = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _fan = await Fans.SignUpAsync(_factory, "fan@example.com", "Fan");
        _other = await Fans.SignUpAsync(_factory, "other@example.com", "Other");
        const string me = "(select member_id from fans.member where email = 'fan@example.com')";
        await Fans.ExecAsync($"insert into fans.artist_follow (member_id, artist_id) select {me}, 7");
        await Fans.ExecAsync($"insert into fans.comment (target_type, target_id, member_id, body) select 'news', 1, {me}, 'Bèl mizik!'");
        await Fans.ExecAsync($"""
            insert into fans.store (member_id, name, shop_url, logo, logo_type, category_id, country_code, phone)
            select {me}, 'Fan Shop', 'https://shop.example.com', '\x89504e47'::bytea, 'image/png', 1, 'HT', '+50937000000'
            """);
        await Fans.ExecAsync($"insert into fans.comment (target_type, target_id, member_id, body) select 'news', 1, member_id, 'Other' from fans.member where email = 'other@example.com'");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [DbFact]
    public async Task Fans_download_everything_kept_about_them()
    {
        Assert.Contains("href=\"/en/account/data\"", await (await _fan.GetAsync("/en/account")).Content.ReadAsStringAsync());
        var r = await _fan.GetAsync("/en/account/data");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/json", r.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("attachment", r.Content.Headers.ContentDisposition?.ToString());
        var text = await r.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        Assert.Equal("fan@example.com", root.GetProperty("member").GetProperty("email").GetString());
        Assert.Equal(7, root.GetProperty("followed_artists")[0].GetProperty("artist_id").GetInt32());
        Assert.Equal("Bèl mizik!", root.GetProperty("comments")[0].GetProperty("body").GetString());
        Assert.Single(root.GetProperty("comments").EnumerateArray()); // not the other fan's
        var shop = root.GetProperty("businesses")[0];
        Assert.Equal("Fan Shop", shop.GetProperty("name").GetString());
        Assert.True(shop.GetProperty("has_logo").GetBoolean());
        Assert.False(shop.TryGetProperty("logo", out _));
        Assert.NotEmpty(root.GetProperty("sign_ins").EnumerateArray());
        Assert.DoesNotContain("token_hash", text);
        Assert.DoesNotContain("code_hash", text);
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.audit_log where event = 'member.export'"));
    }

    [DbFact]
    public async Task Fans_delete_their_account_after_typing_their_email()
    {
        var page = await (await _fan.GetAsync("/en/account/delete")).Content.ReadAsStringAsync();
        Assert.Contains("Your 1 business listing(s), with their photos", page);
        Assert.Contains("To confirm, type your email (fan@example.com)", page);

        var wrong = await _fan.SubmitFormAsync("/en/account/delete", new() { ["ConfirmEmail"] = "other@example.com" });
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("Nothing was deleted", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(2L, await Fans.ScalarAsync("select count(*) from fans.member"));

        var r = await _fan.SubmitFormAsync("/en/account/delete", new() { ["ConfirmEmail"] = " FAN@example.com " });
        Assert.Equal("/en", r.Location());
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.member where email = 'fan@example.com'"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.store"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.artist_follow"));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.comment")); // the other fan's stays
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.login_code where email = 'fan@example.com'"));
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.audit_log where email = 'fan@example.com'"));
        Assert.Equal(1L, await Fans.ScalarAsync("select count(*) from fans.audit_log where event = 'member.delete' and email is null"));

        Assert.Contains("Your account and everything in it has been deleted.", await (await _fan.GetAsync("/en")).Content.ReadAsStringAsync());
        Assert.StartsWith("/en/sign-in", (await _fan.GetAsync("/en/account")).Location());
        Assert.Equal(HttpStatusCode.OK, (await _other.GetAsync("/en/account")).StatusCode);
    }
}
