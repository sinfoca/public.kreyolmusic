using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminProfileTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> SignInAsync(string email, string password)
    {
        var c = _factory.Browser();
        var r = await c.SubmitFormAsync("/admin/sign-in", new() { ["email"] = email, ["password"] = password });
        Assert.Equal("/admin", r.Location());
        return c;
    }

    private static async Task<object?> Q(string sql) => await Fans.ScalarAsync(sql);

    [DbFact]
    public async Task An_admin_edits_their_own_profile_and_preferences()
    {
        var editor = await SignInAsync("editor@example.com", "editor-pass-1");
        var page = await editor.GetStringAsync("/admin/profile");
        Assert.Contains("<h1>My profile</h1>", page);
        Assert.Contains("editor@example.com", page);
        Assert.Contains("You can manage Articles, Community.", page);
        Assert.Contains("value=\"Editor Admin\"", page);
        Assert.Contains("href=\"/admin/profile\"", page);

        var r = await editor.SubmitMultipartAsync("/admin/profile", new()
        {
            ["DisplayName"] = "  Edith Editor ", ["Bio"] = "Kompa writer.", ["Language"] = "fr", ["SiteId"] = "1", ["NotifyArticles"] = "true",
        }, [("Avatar", "me.png", Png)]);
        Assert.Equal("/admin/profile", r.Location());
        Assert.Equal("Edith Editor|Kompa writer.|fr|1|t|admin|https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/avatars/test-1.png",
            await Q("select concat_ws('|', display_name, bio, language, site_id, notify_articles, role, avatar_url) from public.tprofile where id = '00000000-0000-0000-0000-000000000006'"));
        Assert.Equal("new photo", await Q("select detail from fans.admin_log where action = 'profile.save'"));
        page = await editor.GetStringAsync("/admin/profile");
        Assert.Contains("Your profile is saved.", page);
        Assert.Contains("Edith Editor", page);
        Assert.Contains("kreyolmusic/avatars/test-1.png", page);

        // Saving again keeps the picture; removing it clears it. Other profiles are untouched.
        await editor.SubmitMultipartAsync("/admin/profile", new() { ["DisplayName"] = "Edith", ["Language"] = "en", ["SiteId"] = "0" }, []);
        Assert.Equal("Edith|en|0|f|f", await Q("select concat_ws('|', display_name, bio, language, site_id, notify_articles, avatar_url is null) from public.tprofile where id = '00000000-0000-0000-0000-000000000006'"));
        await editor.SubmitMultipartAsync("/admin/profile", new() { ["DisplayName"] = "Edith", ["Language"] = "en", ["RemoveAvatar"] = "true" }, []);
        Assert.Equal(true, await Q("select avatar_url is null from public.tprofile where id = '00000000-0000-0000-0000-000000000006'"));
        Assert.Equal("Steeve M2", await Q("select display_name from public.tprofile where id = '00000000-0000-0000-0000-000000000001'"));
    }

    [DbTheory]
    [InlineData("", "en", "0", "Add the name the community will see.")]
    [InlineData("Edith", "xx", "0", "Choose a language.")]
    [InlineData("Edith", "en", "999", "Check the community.")]
    public async Task Invalid_profiles_are_not_saved(string name, string lang, string site, string message)
    {
        var owner = await SignInAsync("owner@example.com", "owner-pass-1");
        var r = await owner.SubmitMultipartAsync("/admin/profile", new() { ["DisplayName"] = name, ["Language"] = lang, ["SiteId"] = site }, []);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains(WebUtility.HtmlEncode(message), await r.Content.ReadAsStringAsync());
        Assert.Equal("Steeve M2", await Q("select display_name from public.tprofile where id = '00000000-0000-0000-0000-000000000001'"));
    }

    [DbFact]
    public async Task The_profile_page_needs_a_signed_in_admin()
    {
        var r = await _factory.Browser().GetAsync("/admin/profile");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/admin/sign-in?returnUrl=%2Fadmin%2Fprofile", new Uri(new Uri("http://localhost"), r.Location()).PathAndQuery);
    }
}
