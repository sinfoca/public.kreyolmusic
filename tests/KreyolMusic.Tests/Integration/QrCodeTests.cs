using System.Net;
using System.Text.RegularExpressions;
using KreyolMusic.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace KreyolMusic.Tests.Integration;

public sealed class QrCodeTests : IAsyncLifetime
{
    private const string EditorId = "00000000-0000-0000-0000-000000000006";
    private const string New = "/admin/qr-codes/new";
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
        Assert.Equal("/admin", (await client.SubmitFormAsync("/admin/sign-in", new() { ["email"] = $"{who}@example.com", ["password"] = $"{who}-pass-1" })).Location());
        return client;
    }

    private static async Task<string> TextAsync(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    /// <summary>Makes a code and returns it.</summary>
    private static async Task<string> MakeAsync(HttpClient owner, Dictionary<string, string> form)
    {
        var r = await owner.SubmitFormAsync(New + "?kind=" + form["Kind"], form, New);
        var url = r.Location();
        Assert.True(url.Length > 0, r.StatusCode + await r.Content.ReadAsStringAsync());
        Assert.Matches("^/admin/qr-codes/[a-z0-9]{6}$", url);
        return url.Split('/')[^1];
    }

    private static Dictionary<string, string> PageForm(string address) =>
        new() { ["Kind"] = "page", ["Address"] = address, ["PageName"] = "The radio", ["Place"] = "Club window" };

    private async Task<HttpResponseMessage> ScanAsync(string code, string lang = "en", string? agent = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/go/" + code);
        request.Headers.Add("Accept-Language", lang);
        if (agent is not null) request.Headers.TryAddWithoutValidation("User-Agent", agent);
        return await _factory.Browser().SendAsync(request);
    }

    [DbFact]
    public async Task A_page_code_counts_scans_opens_in_the_visitors_language_and_can_be_changed()
    {
        var owner = await AdminAsync();
        Assert.Contains("href=\"/admin/qr-codes\"", await TextAsync(owner, "/admin"));
        Assert.Contains("No QR codes yet.", await TextAsync(owner, "/admin/qr-codes"));
        var code = await MakeAsync(owner, PageForm("http://localhost/en/radio"));

        var r = await ScanAsync(code, "fr");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/fr/radio", r.Location());
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString());
        Assert.Equal("/ht/radio", (await ScanAsync(code, "ht")).Location());
        var page = await TextAsync(owner, "/admin/qr-codes/" + code);
        Assert.Contains("2 scans since it was made, the last on 21 Dec 2026", page);
        Assert.Contains("/go/" + code, page);
        Assert.Contains("Club window", await TextAsync(owner, "/admin/qr-codes"));

        // The printed code stays, its page changes; the scans stay.
        var edit = $"/admin/qr-codes/{code}/edit";
        Assert.Contains("value=\"/en/radio\"", await TextAsync(owner, edit));
        Assert.Equal("/admin/qr-codes/" + code, (await owner.SubmitFormAsync(edit, PageForm("/3/en/news"))).Location());
        Assert.Equal("/3/fr/news", (await ScanAsync(code, "fr")).Location());
        Assert.Contains("3 scans", await TextAsync(owner, "/admin/qr-codes/" + code));

        Assert.Equal("/admin/qr-codes", (await owner.SubmitFormAsync("/admin/qr-codes/" + code, [], $"/admin/qr-codes/{code}?handler=delete")).Location());
        Assert.Equal("/en", (await ScanAsync(code)).Location());
        var log = await TextAsync(owner, "/admin/log");
        foreach (var action in new[] { "qr.create", "qr.change", "qr.delete" }) Assert.Contains(action, log);
    }

    [DbFact]
    public async Task An_event_code_opens_the_event_or_the_events_page_once_it_is_offline()
    {
        var owner = await AdminAsync();
        var id = (await Fans.ScalarAsync("select event_id from public.tevent e where fans.fn_public_admin_event_state(e.event_status, e.review_status) = 'live' order by 1 limit 1"))!.ToString()!;
        var code = await MakeAsync(owner, new() { ["Kind"] = "event", ["TargetId"] = id });
        Assert.DoesNotContain("isn't public now", await TextAsync(owner, "/admin/qr-codes/" + code));
        var opened = (await ScanAsync(code)).Location();
        Assert.StartsWith($"/en/events/{id}/", opened);
        Assert.Equal(HttpStatusCode.OK, (await _factory.Browser().GetAsync(opened)).StatusCode);
        await Fans.ExecAsync($"update public.tevent set event_status = 'unpublished_by_admin', review_status = 'unpublished_by_admin' where event_id = {id}");
        Assert.Equal("/en/events", (await ScanAsync(code)).Location());
        Assert.Contains("isn't public now", await TextAsync(owner, "/admin/qr-codes/" + code));
        // It can still be edited, to note its place.
        var r = await owner.SubmitFormAsync($"/admin/qr-codes/{code}/edit", new() { ["Kind"] = "event", ["TargetId"] = id, ["Place"] = "Flyer" });
        Assert.Equal("/admin/qr-codes/" + code, r.Location());
    }

    [DbFact]
    public async Task Missing_contests_playlists_and_businesses_open_their_lists()
    {
        foreach (var (kind, list) in new[] { ("contest", "/en/contests"), ("playlist", "/en/playlists"), ("business", "/en/marketplace") })
        {
            await Fans.ExecAsync($"insert into fans.short_link (code, kind, target_id, title, created_by, created_at, updated_at) values ('{kind}1', '{kind}', 987654, 'Gone', '{EditorId}', now(), now())");
            Assert.Equal(list, (await ScanAsync(kind + "1")).Location());
        }
        var owner = await AdminAsync();
        foreach (var kind in new[] { "event", "contest", "playlist", "business", "app", "page" })
            Assert.Contains("What should it open?", await TextAsync(owner, $"{New}?kind={kind}&q=zzz"));
    }

    [DbFact]
    public async Task The_app_code_is_counted_then_goes_to_the_app_address()
    {
        var code = await MakeAsync(await AdminAsync(), new() { ["Kind"] = "app" });
        Assert.Equal("/app", (await ScanAsync(code)).Location());
        Assert.Equal(1L, await Fans.ScalarAsync("select sum(scans) from fans.short_link_day"));
    }

    [DbFact]
    public async Task Codes_never_lead_to_another_site_or_a_private_page()
    {
        var owner = await AdminAsync();
        foreach (var bad in new[] { "https://evil.example/en/radio", "//evil.example/en", "https://localhost@evil.example/en", "javascript:alert(1)",
            "/admin", "/go/abc123", "/en/account", "/en/../admin", "/\\evil.example", "https://localhost.evil.example/en", "" })
        {
            var r = await owner.SubmitFormAsync(New + "?kind=page", PageForm(bad), New);
            Assert.True(r.StatusCode == HttpStatusCode.OK, bad);
            Assert.Contains("Paste the address of a public page", await r.Content.ReadAsStringAsync());
        }
        Assert.Equal(0L, await Fans.ScalarAsync("select count(*) from fans.short_link"));
    }

    [DbFact]
    public async Task Only_owners_can_make_or_see_codes()
    {
        var code = await MakeAsync(await AdminAsync(), new() { ["Kind"] = "app" });
        var editor = await AdminAsync("editor");
        Assert.DoesNotContain("href=\"/admin/qr-codes\"", await TextAsync(editor, "/admin"));
        foreach (var url in new[] { "/admin/qr-codes", New, "/admin/qr-codes/" + code, $"/admin/qr-codes/{code}?handler=picture", $"/admin/qr-codes/{code}/edit" })
            Assert.Equal("/admin", (await editor.GetAsync(url)).Location());
        Assert.Equal("not_allowed", await Fans.ScalarAsync($"select * from fans.fn_public_admin_short_link_delete('{EditorId}', '{code}')"));
        Assert.Equal(0L, await Fans.ScalarAsync($"select count(*) from fans.fn_public_admin_short_link_list('{EditorId}', null, now())"));
    }

    [DbFact]
    public async Task Pictures_download_as_svg_and_as_a_large_png()
    {
        var owner = await AdminAsync();
        var code = await MakeAsync(owner, new() { ["Kind"] = "app" });
        var svg = await TextAsync(owner, $"/admin/qr-codes/{code}?handler=picture&format=svg");
        Assert.StartsWith("<svg", svg);
        Assert.Contains("<image", svg);
        Assert.DoesNotContain("<image", await TextAsync(owner, $"/admin/qr-codes/{code}?handler=picture&format=svg&logo=false"));
        var r = await owner.GetAsync($"/admin/qr-codes/{code}?handler=picture&format=png");
        Assert.Equal("image/png", r.Content.Headers.ContentType!.MediaType);
        using var png = SKBitmap.Decode(await r.Content.ReadAsByteArrayAsync());
        Assert.True(png.Width >= 2000 && png.Width == png.Height);
    }
}
