using System.Net;
using System.Text.RegularExpressions;

namespace KreyolMusic.Tests.Integration;

internal static partial class Http
{
    /// <summary>GETs a page and POSTs its form with the antiforgery token, like a browser would.</summary>
    public static async Task<HttpResponseMessage> SubmitFormAsync(this HttpClient client, string pageUrl,
        Dictionary<string, string> fields, string? postUrl = null, string? accept = null)
    {
        var page = await client.GetAsync(pageUrl);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        var token = AntiforgeryToken().Match(html).Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token), "page has no antiforgery token");
        var form = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        var request = new HttpRequestMessage(HttpMethod.Post, postUrl ?? pageUrl) { Content = new FormUrlEncodedContent(form) };
        if (accept is not null) request.Headers.Add("Accept", accept);
        return await client.SendAsync(request);
    }

    /// <summary>The business form: like SubmitMultipartAsync, with "Ways" and "Serves" given as "visit chat" and sent
    /// as one value for each ticked box.</summary>
    public static Task<HttpResponseMessage> SubmitBusinessAsync(this HttpClient client, string pageUrl,
        Dictionary<string, string> fields, params (string Field, string FileName, byte[] Bytes)[] files)
    {
        string[] boxes = ["Ways", "Serves"];
        return client.SubmitMultipartAsync(pageUrl, fields.Where(f => !boxes.Contains(f.Key)).ToDictionary(), files,
            boxes.Where(fields.ContainsKey).SelectMany(b => fields[b].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => (b, v))));
    }

    /// <summary>Like SubmitFormAsync, but sends multipart/form-data with an optional file.</summary>
    public static async Task<HttpResponseMessage> SubmitMultipartAsync(this HttpClient client, string pageUrl,
        Dictionary<string, string> fields, (string Field, string FileName, byte[] Bytes)? file = null) =>
        await client.SubmitMultipartAsync(pageUrl, fields, file is { } one ? [one] : []);

    /// <summary>Like SubmitFormAsync, but sends multipart/form-data with any number of files.</summary>
    public static async Task<HttpResponseMessage> SubmitMultipartAsync(this HttpClient client, string pageUrl,
        Dictionary<string, string> fields, IReadOnlyList<(string Field, string FileName, byte[] Bytes)> files,
        IEnumerable<(string Field, string Value)>? extra = null)
    {
        var page = await client.GetAsync(pageUrl);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var token = AntiforgeryToken().Match(await page.Content.ReadAsStringAsync()).Groups[1].Value;
        var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" } };
        foreach (var (k, v) in fields) form.Add(new StringContent(v), k);
        foreach (var (k, v) in extra ?? []) form.Add(new StringContent(v), k);
        foreach (var f in files) form.Add(new ByteArrayContent(f.Bytes), f.Field, f.FileName);
        return await client.PostAsync(pageUrl, form);
    }

    public static string Location(this HttpResponseMessage r) => r.Headers.Location?.OriginalString ?? "";

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}
