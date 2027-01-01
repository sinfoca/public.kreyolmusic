using System.Net;

namespace KreyolMusic.Tests.Integration;

/// <summary>The To do page, the numbers in the menu, the home page and the search box. Today is 2026-12-21.</summary>
public sealed class AdminTodoTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();
    private HttpClient _owner = null!;

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        _owner = await SignInAsync("owner");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<HttpClient> SignInAsync(string who)
    {
        var c = _factory.Browser();
        Assert.Equal("/admin", (await c.AdminSignInAsync(_factory, new() { ["email"] = $"{who}@example.com", ["password"] = $"{who}-pass-1" })).Location());
        return c;
    }

    private static async Task<string> Html(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    private static Task<object?> Q(string sql) => Fans.ScalarAsync(sql);

    private static Task<HttpResponseMessage> AnswerAsync(HttpClient c, string item, string answer, string url = "/admin/todo") =>
        c.SubmitFormAsync(url, new() { ["item"] = item, ["answer"] = answer });

    private async Task<long> CommentAsync(string body, string at)
    {
        if (await Q("select count(*) from fans.member where email = 'fan@example.com'") is 0L) await Fans.SignUpAsync(_factory, "fan@example.com", "Fan");
        return (long)(await Q($"insert into fans.comment (target_type, target_id, member_id, body, created_at) select 'news', 1538, member_id, '{body}', '{at}' from fans.member where email = 'fan@example.com' returning comment_id"))!;
    }

    [DbFact]
    public async Task Answering_a_post_opens_the_next_one()
    {
        var first = await CommentAsync("The first one", "2026-12-19");
        var second = await CommentAsync("The second one", "2026-12-20");
        var page = await Html(_owner, "/admin/todo?kind=posts");
        Assert.Contains("Fan posts <span>2</span>", page);
        Assert.Contains("1 of 2", page);
        Assert.Contains("<p class=\"text\">The first one</p>", page);
        Assert.Contains("2 days ago", page);

        var r = await AnswerAsync(_owner, $"comment-{first}", "yes", "/admin/todo?kind=posts");
        Assert.Equal($"/admin/todo?kind=posts&item=comment-{second}", r.Location());
        Assert.Equal("active", await Q($"select status from fans.comment where comment_id = {first}"));
        Assert.Equal("community.active", await Q("select action from fans.admin_log order by log_id desc limit 1"));
        page = await Html(_owner, r.Location());
        Assert.Contains("Approved: Comment on an article", page);
        Assert.Contains("<p class=\"text\">The second one</p>", page);

        // Two people answer the same post: the second answer changes nothing.
        r = await AnswerAsync(_owner, $"comment-{first}", "no", "/admin/todo?kind=posts");
        Assert.Contains("no longer waits", await Html(_owner, r.Location()));
        Assert.Equal("active", await Q($"select status from fans.comment where comment_id = {first}"));

        Assert.Equal("/admin/todo?kind=posts", (await AnswerAsync(_owner, $"comment-{second}", "no", "/admin/todo?kind=posts")).Location());
        Assert.Equal("inactive", await Q($"select status from fans.comment where comment_id = {second}"));
        Assert.Contains("All done here.", await Html(_owner, "/admin/todo?kind=posts"));
    }

    [DbFact]
    public async Task Publishing_an_article_or_event_keeps_everything_else()
    {
        await Q("""
            update public.tnews set news_media = 'i', news_media_content = 'kreyolmusic/img/keep.jpg', hero_date = '2027-01-03', hero_date_end = '2027-01-05', news_is_breaking = true where news_id = 1600;
            insert into public.tevent (event_id, site_id, event_status, review_status, event_date_start, event_date_end, object_category, event_media, event_media_content, event_action_url, event_x_url, hero_date)
            values (80, 5, 'ac', 'pending', '2026-12-26', '2026-12-27', 'event', 'image', 'https://example.com/keep.png', 'https://tickets.example.com', 'https://x.com/a', '2026-12-25');
            insert into public.tevent_localized (event_id, el_lang, el_title, el_short_description, el_description, el_action_text, is_original_version)
            values (80, 'en', 'Zouk night', 'An evening of zouk', '<p>With a live band</p>', 'Get tickets', true), (80, 'fr', 'Soirée zouk', 'Une soirée zouk', null, 'Billets', false);
            insert into fans.event_place (event_id, is_online, venue, city, country_code) values (80, false, 'Parc Jarry', 'Montréal', 'CA');
            select 1
            """);
        const string article = "select concat_ws('|', n.site_id, n.article_subcategory_id, n.news_media_content, n.hero_date, n.hero_date_end, n.news_is_breaking, l.nl_lang, l.nl_title, l.nl_short_description, l.nl_description) from public.tnews n join public.tnews_localized l using (news_id) where n.news_id = 1600 order by l.nl_id limit 1";
        const string ev = "select string_agg(concat_ws('|', e.site_id, e.object_category, e.event_date_start, e.event_date_end, e.event_media, e.event_media_content, e.event_action_url, e.event_x_url, e.hero_date, l.el_lang, l.el_title, l.el_short_description, l.el_description, l.el_action_text, p.venue, p.city, p.country_code), '/' order by l.el_lang) from public.tevent e join public.tevent_localized l using (event_id) join fans.event_place p on p.event_id = e.event_id where e.event_id = 80";
        var (articleBefore, eventBefore) = (await Q(article), await Q(ev));

        Assert.Contains("Read the full text", await Html(_owner, "/admin/todo?item=event-80"));
        await AnswerAsync(_owner, "article-1600", "yes");
        await AnswerAsync(_owner, "event-80", "yes");
        Assert.Equal("published", await Q("select review_status from public.tnews where news_id = 1600"));
        Assert.Equal("published", await Q("select review_status from public.tevent where event_id = 80"));
        Assert.Equal(articleBefore, await Q(article));
        Assert.Equal(eventBefore, await Q(ev));
    }

    [DbFact]
    public async Task What_cannot_be_published_yet_says_why()
    {
        await Q("""
            insert into public.tevent (event_id, site_id, event_status, review_status, event_date_start, object_category) values (80, 5, 'ac', 'pending', '2026-12-26', 'event');
            insert into public.tevent_localized (event_id, el_lang, el_title, is_original_version) values (80, 'en', 'Zouk night', true);
            select 1
            """);
        var r = await AnswerAsync(_owner, "event-80", "yes");
        Assert.Contains("“Zouk night” was not saved. Add a short description.", await Html(_owner, r.Location()));
        Assert.Equal("pending", await Q("select review_status from public.tevent where event_id = 80"));
    }

    [DbFact]
    public async Task Managers_only_see_and_answer_their_sections()
    {
        await Q("insert into public.tevent (event_id, site_id, event_status, review_status, event_date_start, object_category) values (80, 5, 'ac', 'pending', '2026-12-26', 'event'); select 1");
        var comment = await CommentAsync("For the editor", "2026-12-20");
        var editor = await SignInAsync("editor"); // News and Community
        var page = await Html(editor, "/admin/todo");
        Assert.Contains("For the editor", page);
        Assert.Contains("item=article-1600", page);
        Assert.DoesNotContain("kind=events", page);
        Assert.DoesNotContain("kind=listings", page);
        Assert.DoesNotContain("item=event-80", await Html(editor, "/admin/todo?kind=events"));

        var r = await AnswerAsync(editor, "event-80", "yes");
        Assert.Contains("no longer waits", await Html(editor, r.Location()));
        Assert.Equal("pending", await Q("select review_status from public.tevent where event_id = 80"));
        Assert.Equal(HttpStatusCode.BadRequest, (await AnswerAsync(editor, $"comment-{comment}", "maybe")).StatusCode);
    }

    [DbFact]
    public async Task The_home_page_counts_what_waits_and_the_menu_agrees()
    {
        await CommentAsync("Waiting", "2026-12-20 15:00+00");
        var editor = await SignInAsync("editor");
        var home = await Html(editor, "/admin");
        Assert.Contains("2 things are waiting for you.", home);
        Assert.Contains("href=\"/admin/todo?kind=posts\"", home);
        Assert.Contains("Oldest from yesterday", home);
        Assert.Contains("The quiz has no questions left.", home);
        Assert.Contains(">New fans</p><strong>1</strong>", home);
        Assert.Contains("<h2 class=\"card-head\">Most read this week</h2>", home);
        Assert.DoesNotContain("Coming up", home);
        Assert.Contains("To do (2)", home);
        Assert.DoesNotContain("@if", home);
        Assert.Contains("Coming up", await Html(_owner, "/admin"));
        var menu = await Html(editor, "/admin/menu");
        Assert.Matches(@"Fan posts\s*<b>1</b>", menu);
        Assert.DoesNotContain("Settings", menu);
    }

    [DbFact]
    public async Task Search_finds_by_name_only_in_your_sections()
    {
        await Fans.SignUpAsync(_factory, "fan@example.com", "Makaya Fan");
        var page = await Html(_owner, "/admin/search?q=makaya");
        Assert.Contains("href=\"/admin/articles/1538\"", page);
        Assert.Contains("href=\"/admin/events/69\"", page);
        Assert.Contains("fan@example.com", page);
        Assert.Contains("href=\"/admin/artists/5\"", await Html(_owner, "/admin/search?q=dug"));
        Assert.Contains("Nothing found for “zzzz”.", await Html(_owner, "/admin/search?q=zzzz"));

        var editor = await SignInAsync("editor");
        var theirs = await Html(editor, "/admin/search?q=makaya");
        Assert.Contains("href=\"/admin/articles/1538\"", theirs);
        Assert.DoesNotContain("/admin/events/69", theirs);
        Assert.Contains("Nothing found", await Html(editor, "/admin/search?q=dug"));
    }
}
