using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminArticlesTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _editor = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _editor = _factory.Browser();
        var r = await _editor.AdminSignInAsync(_factory, new() { ["email"] = "editor@example.com", ["password"] = "editor-pass-1" });
        Assert.Equal("/admin", r.Location());
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<string> PageAsync(string url)
    {
        var r = await _editor.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync();
    }

    [DbFact]
    public async Task News_admins_see_every_article_with_its_state_and_translations()
    {
        var home = await PageAsync("/admin/figures");
        Assert.Contains("href=\"/admin/articles?state=pending\"", home);
        Assert.Contains("<strong>4</strong><span>Live articles</span>", home);
        var html = await PageAsync("/admin/articles");
        Assert.Contains("Makaya: The Sacred Power of Leaves", html);
        Assert.Contains("All <span>5</span>", html);
        Assert.Contains("Live <span>4</span>", html);
        Assert.Contains("To review <span>1</span>", html);
        Assert.Contains("class=\"state state-live\"", html);
        Assert.Contains("title=\"Written in English\"", html);
        Assert.Matches(@"[1-7] of 7</span>", html);
        Assert.Contains("href=\"/admin/articles/1538\"", html);
        Assert.Contains("href=\"/admin/articles/new\"", html);
        Assert.Contains("href=\"/en/news/1538/", html);
    }

    [DbFact]
    public async Task Filters_narrow_the_list()
    {
        var pending = await PageAsync("/admin/articles?state=pending");
        Assert.Contains("article-1600", pending);
        Assert.DoesNotContain("article-1538", pending);

        var search = await PageAsync("/admin/articles?q=makaya");
        Assert.Contains("article-1538", search);
        Assert.DoesNotContain("article-1372", search);

        var culture = await PageAsync("/admin/articles?culture=5");
        Assert.Contains("article-1372", culture);
        Assert.DoesNotContain("article-1538", culture);

        var author = await PageAsync("/admin/articles?author=steeve");
        Assert.Contains("article-1538", author);
        Assert.DoesNotContain("article-1372", author);

        Assert.Contains("No articles match.", await PageAsync("/admin/articles?q=%25_nothing"));
    }

    [DbFact]
    public async Task Admins_without_news_cannot_open_articles()
    {
        await Fans.ExecAsync("update fans.admin_access set sections = '{community}' where user_id = '00000000-0000-0000-0000-000000000006'");
        var r = await _editor.GetAsync("/admin/articles");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/admin", r.Location());
    }
}
