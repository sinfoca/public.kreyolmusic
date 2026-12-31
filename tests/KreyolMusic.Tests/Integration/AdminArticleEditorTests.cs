using System.Net;

namespace KreyolMusic.Tests.Integration;

public sealed class AdminArticleEditorTests : IAsyncLifetime
{
    private const string EditorId = "00000000-0000-0000-0000-000000000006";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _editor = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _editor = _factory.Browser();
        var r = await _editor.SubmitFormAsync("/admin/sign-in", new() { ["email"] = "editor@example.com", ["password"] = "editor-pass-1" });
        Assert.Equal("/admin", r.Location());
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static Dictionary<string, string> Form(string intent, string title = "Kompa Night in Montréal",
        string body = "<h2>Big night</h2><p>The <strong>band</strong> played.</p><script>alert(1)</script><p onclick=\"x()\">Encore</p>") => new()
    {
        ["ArticleTitle"] = title, ["Language"] = "en", ["SiteId"] = "1", ["SubcategoryId"] = "4", ["HeroDate"] = "2027-01-15",
        ["Summary"] = "A great show.", ["Body"] = body, ["IsBreaking"] = "true", ["intent"] = intent,
    };

    private static async Task<object?> Q(string sql) => await Fans.ScalarAsync(sql);

    [DbFact]
    public async Task Publishing_a_new_article_writes_it_like_the_current_admin()
    {
        var page = await (await _editor.GetAsync("/admin/articles/new")).Content.ReadAsStringAsync();
        Assert.Contains("name=\"ArticleTitle\"", page);
        Assert.Contains("admin-editor.js", page);
        Assert.Contains("admin-image-crop.js", page);
        Assert.Contains("class=\"cropper\"", page);

        var r = await _editor.SubmitMultipartAsync("/admin/articles/new", Form("publish"), [("Image", "photo.png", Png)]);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var id = long.Parse(r.Location().Split('/').Last());
        Assert.Equal("published|published|1|4|Music & Dance|i|kreyolmusic/img/test-1.png|" + EditorId + "|2027-01-15|t|t|t",
            await Q($"select concat_ws('|', news_status, review_status, site_id, article_subcategory_id, object_category, news_media, news_media_content, author_id, hero_date, news_is_breaking, published_at is not null, published_by = author_id) from public.tnews where news_id = {id}"));
        var body = (string)(await Q($"select nl_description from public.tnews_localized where news_id = {id} and nl_lang = 'en' and is_original_text"))!;
        Assert.Contains("<h2>Big night</h2>", body);
        Assert.Contains("<strong>band</strong>", body);
        Assert.DoesNotContain("script", body);
        Assert.DoesNotContain("onclick", body);
        Assert.Equal("article.create", await Q("select action from fans.admin_log where action like 'article.%'"));

        Assert.Contains("Published.", await (await _editor.GetAsync($"/admin/articles/{id}")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await _factory.Browser().GetAsync($"/en/news/{id}/kompa-night-in-montreal")).StatusCode);
    }

    [DbFact]
    public async Task The_hero_dates_can_be_a_range()
    {
        const string saved = "select concat_ws('|', hero_date, hero_date_end) from public.tnews where news_id = 1372";
        var form = Form("keep");
        (form["HeroDate"], form["HeroEnd"]) = ("2027-02-10", "2027-02-15");
        Assert.Equal("/admin/articles/1372", (await _editor.SubmitMultipartAsync("/admin/articles/1372", form, [])).Location());
        Assert.Equal("2027-02-10|2027-02-15", await Q(saved));
        Assert.Contains("name=\"HeroEnd\" value=\"2027-02-15\"", await _editor.GetStringAsync("/admin/articles/1372"));

        form["HeroEnd"] = "2027-02-09";
        Assert.Contains("id=\"hero-end-error\">The hero end date (9 Feb 2027) is before", await (await _editor.SubmitMultipartAsync("/admin/articles/1372", form, [])).Content.ReadAsStringAsync());
        (form["HeroDate"], form["HeroEnd"]) = ("", "2027-02-15");
        Assert.Contains("Add the hero start date", await (await _editor.SubmitMultipartAsync("/admin/articles/1372", form, [])).Content.ReadAsStringAsync());
        Assert.Equal("2027-02-10|2027-02-15", await Q(saved));

        // Empty means one day.
        (form["HeroDate"], form["HeroEnd"]) = ("2027-02-10", "");
        await _editor.SubmitMultipartAsync("/admin/articles/1372", form, []);
        Assert.Equal("2027-02-10", await Q(saved));
    }

    [DbFact]
    public async Task Saving_for_review_keeps_it_off_the_site()
    {
        var r = await _editor.SubmitMultipartAsync("/admin/articles/new", Form("review"), []);
        var id = long.Parse(r.Location().Split('/').Last());
        Assert.Equal("pending|pending|null", await Q($"select concat_ws('|', news_status, review_status, coalesce(news_media, 'null')) from public.tnews where news_id = {id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await _factory.Browser().GetAsync($"/en/news/{id}/kompa-night-in-montreal")).StatusCode);
    }

    [DbFact]
    public async Task Editing_shows_cleaned_text_and_keeps_the_status()
    {
        var page = await (await _editor.GetAsync("/admin/articles/1372")).Content.ReadAsStringAsync();
        Assert.Contains("Gordon Henderson", page);
        Assert.DoesNotContain("alert(1)", page);

        var r = await _editor.SubmitMultipartAsync("/admin/articles/1372", Form("keep", "Gordon Henderson, updated"), []);
        Assert.Equal("/admin/articles/1372", r.Location());
        Assert.Equal("published|published|Gordon Henderson, updated",
            await Q("select concat_ws('|', n.news_status, n.review_status, l.nl_title) from public.tnews n join public.tnews_localized l on l.news_id = n.news_id and l.nl_lang = 'en' where n.news_id = 1372"));
        Assert.Equal("kreyolmusic/img/dominica-gordon-henderson.jpg", await Q("select news_media_content from public.tnews where news_id = 1372"));
    }

    [DbFact]
    public async Task Translations_are_edited_separately_and_can_be_refreshed()
    {
        await Fans.ExecAsync("insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_description, is_original_text) values (1538, 'fr', 'Makaya (fr)', '<p>fr</p>', false), (1538, 'zh', 'Makaya (zh)', '<p>zh</p>', false) on conflict do nothing");
        var fr = await (await _editor.GetAsync("/admin/articles/1538?lang=fr")).Content.ReadAsStringAsync();
        Assert.Contains("You're editing the", fr);
        var form = Form("keep", "Makaya en français", "<p>Texte</p>");
        form["Language"] = "fr";
        var r = await _editor.SubmitMultipartAsync("/admin/articles/1538?lang=fr", form, []);
        Assert.Equal("/admin/articles/1538?lang=fr", r.Location());
        Assert.Equal("Makaya en français", await Q("select nl_title from public.tnews_localized where news_id = 1538 and nl_lang = 'fr'"));
        Assert.Equal("Makaya: The Sacred Power of Leaves", await Q("select nl_title from public.tnews_localized where news_id = 1538 and nl_lang = 'en'"));

        var en = Form("keep", "Makaya: The Sacred Power of Leaves", "<p>New English text</p>");
        en["RefreshTranslations"] = "true";
        await _editor.SubmitMultipartAsync("/admin/articles/1538", en, []);
        Assert.Equal("en", await Q("select string_agg(nl_lang, ',') from public.tnews_localized where news_id = 1538"));
    }

    [DbFact]
    public async Task Taking_offline_and_removing_the_image()
    {
        var form = Form("offline", "Makaya: The Sacred Power of Leaves");
        form["RemoveImage"] = "true";
        await _editor.SubmitMultipartAsync("/admin/articles/1538", form, []);
        Assert.Equal("unpublished_by_admin|unpublished_by_admin|null",
            await Q("select concat_ws('|', news_status, review_status, coalesce(news_media_content, 'null')) from public.tnews where news_id = 1538"));
        Assert.Equal("article.offline", await Q("select action from fans.admin_log where action like 'article.%'"));
    }

    [DbFact]
    public async Task Problems_are_explained_and_nothing_is_saved()
    {
        var before = await Q("select count(*) from public.tnews");
        var r = await _editor.SubmitMultipartAsync("/admin/articles/new", Form("publish", body: "<script>x</script>"), []);
        Assert.Contains("Write the article", await r.Content.ReadAsStringAsync());
        r = await _editor.SubmitMultipartAsync("/admin/articles/new", Form("publish"), [("Image", "x.gif", "GIF89a"u8.ToArray())]);
        Assert.Contains("JPEG, PNG or WebP", await r.Content.ReadAsStringAsync());
        Assert.Equal(before, await Q("select count(*) from public.tnews"));
        Assert.Empty(_factory.ArticleImages.Uploaded);

        Assert.Equal("not_allowed", await Q(
            "select outcome from fans.fn_public_admin_article_save('00000000-0000-0000-0000-000000000002', null, 1, 4, 'en', 't', null, '<p>b</p>', false, null, null, false, 'publish', false, now())"));
    }
}
