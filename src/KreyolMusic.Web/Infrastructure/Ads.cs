using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Google AdSense. The publisher ID alone only serves /ads.txt, which proves the site is ours.
/// Ads show once Enabled is true and the ad units' ids are filled in.</summary>
public sealed class AdsOptions
{
    public const string Section = "Ads";
    public bool Enabled { get; set; }
    /// <summary>"pub-" and 16 digits, as in the AdSense account. Public: it is in every page that shows an ad.</summary>
    public string PublisherId { get; set; } = "";
    /// <summary>The ad unit in the middle of a long article.</summary>
    public string MiddleSlot { get; set; } = "";
    /// <summary>The ad unit after an article.</summary>
    public string EndSlot { get; set; } = "";
    /// <summary>False asks Google for ads chosen by the page, not by what the visitor did on other sites.</summary>
    public bool Personalized { get; set; }

    public string ClientId => "ca-" + PublisherId;
}

/// <summary>Where the ads of one article go: BodyStart, an ad, BodyEnd when BodyEnd isn't null, and an ad after the article.</summary>
public sealed record AdPlan(string BodyStart, string? BodyEnd, bool AtEnd)
{
    public bool Any => BodyEnd is not null || AtEnd;
}

/// <summary>Keeps ads few: none on a short article, one after a medium one, and a second in the middle of a long one.</summary>
public static class AdPlanner
{
    /// <summary>Characters of text, about 200 and 600 words. Google refuses pages with more ads than content.</summary>
    public const int OneAd = 1200, TwoAds = 3500;
    /// <summary>Text that must stand before and after an ad in the middle.</summary>
    private const int Around = 900;

    /// <summary>AdSense doesn't support Haitian Creole: an ad on a page in it breaks Google's publisher policies.</summary>
    public static bool Allowed(string pageLang, string textLang) => pageLang != "ht" && textLang != "ht";

    public static AdPlan Plan(string safeBody, AdsOptions ads)
    {
        var none = new AdPlan(safeBody, null, false);
        if (!ads.Enabled || ads.PublisherId.Length == 0) return none;
        var body = new HtmlParser().ParseDocument(safeBody).Body!;
        var total = Length(body);
        if (total < OneAd) return none;
        var atEnd = ads.EndSlot.Length > 0;
        if (total < TwoAds || ads.MiddleSlot.Length == 0) return none with { AtEnd = atEnd };

        // The gap between two blocks of text nearest to the middle, never beside a picture or a video.
        var blocks = body.ChildNodes.ToList();
        var (best, distance, before) = (-1, int.MaxValue, 0);
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is IElement next && before >= Around && total - before >= Around
                && Math.Abs(total / 2 - before) < distance && next.Matches("p, h2, h3") && IsText(next)
                && next.PreviousElementSibling is { } last && last.Matches("p") && IsText(last))
                (best, distance) = (i, Math.Abs(total / 2 - before));
            before += Length(blocks[i]);
        }
        if (best < 0) return none with { AtEnd = atEnd };
        return new AdPlan(string.Concat(blocks.Take(best).Select(Html)), string.Concat(blocks.Skip(best).Select(Html)), atEnd);
    }

    private static int Length(INode node) => node.TextContent.Trim().Length;
    private static bool IsText(IElement e) => Length(e) > 0 && e.QuerySelector("img, picture, video, audio, iframe") is null;
    private static string Html(INode node) => node is IElement e ? e.OuterHtml : node is IText ? System.Net.WebUtility.HtmlEncode(node.TextContent) : "";
}

/// <summary>On a page with ads, only scripts that carry the page's one-time code run (see SecurityHeadersMiddleware):
/// this gives the code to every script tag in our own pages. Elsewhere it does nothing.</summary>
[HtmlTargetElement("script")]
public sealed class ScriptNonceTagHelper : TagHelper
{
    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (ViewContext.HttpContext.Items[SecurityHeadersMiddleware.AdPage] is string nonce)
            output.Attributes.SetAttribute("nonce", nonce);
    }
}
