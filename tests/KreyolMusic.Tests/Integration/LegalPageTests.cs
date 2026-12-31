using System.Net;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests.Integration;

public sealed class LegalPageTests : IAsyncLifetime
{
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is not null) await KreyolWebFactory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [DbTheory]
    [InlineData("terms-of-use", "legal.terms", 7)]
    [InlineData("user-agreements", "legal.agreements", 6)]
    [InlineData("community-guidelines", "legal.guidelines", 6)]
    public async Task All_texts_are_complete_in_every_language(string path, string key, int sections)
    {
        var client = _factory.Browser();
        foreach (var lang in Languages.All)
        {
            var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/{lang}/{path}"));
            Assert.Contains($"<h1>{UiText.Get(lang, key + ".title")}</h1>", html);
            if (path != "community-guidelines") Assert.Contains(UiText.Get(lang, "legal.updated"), html);
            for (var i = 1; i <= sections; i++)
            {
                var text = UiText.Get(lang, $"{key}.{i}.text");
                Assert.Contains($"<p>{text}</p>", html);
                if (lang != "en") Assert.NotEqual(UiText.Get("en", $"{key}.{i}.text"), text);
            }
            Assert.DoesNotContain("legal.terms.", html); // every label has a text
            Assert.DoesNotContain("legal.agreements.", html);
            Assert.DoesNotContain("legal.guidelines.", html);
        }
    }

    [DbFact]
    public async Task The_live_sites_addresses_lead_to_the_visitors_language()
    {
        foreach (var path in new[] { "/terms-of-use", "/user-agreements" })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Accept-Language", "fr-CA");
            var r = await _factory.Browser().SendAsync(request);
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            Assert.Equal("/fr" + path, r.Location());
        }
    }

    [DbFact]
    public async Task Joining_links_both_texts_beside_the_checkbox_in_every_language()
    {
        var client = _factory.Browser();
        await client.SubmitFormAsync("/en/sign-in", new() { ["Email"] = "new@example.com" });
        await client.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = _factory.Email.LastCodeFor("new@example.com") });
        foreach (var lang in Languages.All)
        {
            var html = await client.GetStringAsync($"/{lang}/join");
            var label = html[html.IndexOf("name=\"AcceptTerms\"", StringComparison.Ordinal)..];
            label = label[..label.IndexOf("</label>", StringComparison.Ordinal)];
            Assert.Contains($"href=\"/{lang}/terms-of-use\"", label);
            Assert.Contains($"href=\"/{lang}/user-agreements\"", label);
            Assert.DoesNotContain("[", label);
        }
    }
}
