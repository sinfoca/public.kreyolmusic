using System.Globalization;
using KreyolMusic.Core.Market;
using Microsoft.AspNetCore.Html;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The badge, stars and small line icons of the trust features (drawn with CSS colours, see site.css).</summary>
public static class TrustIcons
{
    public static IHtmlContent Shield(int size = 20) => new HtmlString(
        $"<svg class=\"shield\" aria-hidden=\"true\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\">"
        + "<path class=\"plate\" d=\"M12 1.8l8.6 3v6.4c0 5.2-3.5 9.3-8.6 11C6.9 20.5 3.4 16.4 3.4 11.2V4.8z\"/><path class=\"tick\" d=\"M7.8 12l3 3 5.6-6\"/></svg>");

    public static IHtmlContent Star(bool on = true, int size = 18) => new HtmlString(OneStar(on, size));

    /// <summary>Five stars, with "4 out of 5 stars" for screen readers.</summary>
    public static IHtmlContent Stars(int n, string lang, int size = 18) => new HtmlString(
        $"<span class=\"stars\" role=\"img\" aria-label=\"{System.Net.WebUtility.HtmlEncode(UiText.Format(lang, "trust.outOf", n))}\">"
        + string.Concat(Enumerable.Range(1, 5).Select(i => OneStar(i <= n, size))) + "</span>");

    public static IHtmlContent Line(string icon, int size = 18) => new HtmlString(
        $"<svg class=\"way-icon\" aria-hidden=\"true\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\"><path d=\"{Path(icon)}\"/></svg>");

    private static string OneStar(bool on, int size) =>
        $"<svg class=\"star{(on ? " on" : "")}\" aria-hidden=\"true\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\">"
        + "<path d=\"M12 2.5l2.9 6.1 6.6.9-4.8 4.6 1.2 6.6L12 17.5l-5.9 3.2 1.2-6.6L2.5 9.5l6.6-.9z\"/></svg>";

    private static string Path(string icon) => icon switch
    {
        "check" => "M5 12.5l4.5 4.5L19 7.5",
        "flag" => "M6 21V4h11l-2 4 2 4H6",
        "warn" => "M12 4l9 16H3zM12 10v4M12 17v.5",
        "receipt" => "M6 3h12v18l-3-2-3 2-3-2-3 2zM9 8h6M9 12h6",
        _ => "",
    };
}

/// <summary>How grades and dates read in the trust features.</summary>
public static class TrustText
{
    /// <summary>"4.5", or "4,5" where a comma is used.</summary>
    public static string Grade(decimal average, string lang) =>
        Math.Round(average, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.GetCultureInfo(lang == "ht" ? "fr" : lang));

    public static string Count(int reviews, string lang) =>
        reviews == 1 ? UiText.Get(lang, "trust.review1") : UiText.Format(lang, "trust.reviews", reviews);

    /// <summary>"June 2027".</summary>
    public static string Month(DateOnly d, string lang) => lang is "zh" or "ja" ? $"{d.Year}年{d.Month}月"
        : lang is "es" or "pt" ? $"{EventDates.MonthAndDay(d.Month, null, lang)} de {d.Year}"
        : $"{EventDates.MonthAndDay(d.Month, null, lang)} {d.Year}";

    public static string Month(DateTimeOffset at, string lang) => Month(DateOnly.FromDateTime(ContestText.Local(at)), lang);
    public static string Day(DateTimeOffset at, string lang) => ContestText.Day(at, lang);
}

/// <summary>Reads the pictures and papers members send.</summary>
public static class TrustUploads
{
    public const string Images = "image/png,image/jpeg,image/webp";
    public const string Papers = Images + ",application/pdf";
    public const long MaxRequest = 3L * TrustRules.MaxFileBytes + 1024 * 1024;

    /// <summary>Ok is false when a file was sent but can't be used (wrong kind or too big).</summary>
    public static async Task<(bool Ok, PrivateFile? File)> ReadAsync(IFormFile? f, bool allowPdf, CancellationToken ct)
    {
        if (f is null || f.Length == 0) return (true, null);
        if (f.Length > TrustRules.MaxFileBytes) return (false, null);
        using var ms = new MemoryStream();
        await f.CopyToAsync(ms, ct);
        var file = TrustRules.File(ms.ToArray(), allowPdf);
        return (file is not null, file);
    }
}
