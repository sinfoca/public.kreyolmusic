using System.Text;
using KreyolMusic.Core.Links;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/qr-codes/{code} (owners only): one QR code, its files to print and its scans.</summary>
public sealed class QrCodeModel(CurrentAdmin current, IShortLinkStore links, ShortLinkService service, ShortLinkPages pages, TimeProvider time)
    : AdminPageModel(current)
{
    public const int Days = 30;

    protected override bool RequiresOwner => true;

    public ShortLink Item { get; private set; } = null!;
    public string Url { get; private set; } = "";
    public bool IsTemporary => pages.IsTemporary;
    /// <summary>The page it opens now, in English.</summary>
    public string OpensPath { get; private set; } = "";
    /// <summary>What it should open isn't public (yet, or any more), so it opens the list.</summary>
    public bool IsHidden => Item.Target.TargetId is { } id && !OpensPath.Contains($"/{id}/");
    public IReadOnlyList<(DateOnly, long)> Daily { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string code, CancellationToken ct)
    {
        if (await links.GetAsync(Admin.UserId, code, time.GetUtcNow(), ct) is not { } item) return NotFound();
        (Item, Url, Title) = (item, pages.Url(code), "QR code: " + item.Target.Title);
        OpensPath = await pages.PathAsync(item.Target, Languages.Default, ct);
        var first = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(1 - Days);
        var days = await links.DaysAsync(Admin.UserId, code, first, ct);
        Daily = Enumerable.Range(0, Days).Select(i => first.AddDays(i)).Select(d => (d, days.GetValueOrDefault(d))).ToList();
        return Page();
    }

    /// <summary>The code as a picture. format: "svg" or "png"; logo=false leaves the logo out.</summary>
    public async Task<IActionResult> OnGetPictureAsync(string code, CancellationToken ct, string format = "svg", bool logo = true)
    {
        if (await links.GetAsync(Admin.UserId, code, time.GetUtcNow(), ct) is null) return NotFound();
        var url = pages.Url(code);
        return format == "png" ? File(QrPrint.Png(url, logo), "image/png") : File(Encoding.UTF8.GetBytes(QrPrint.Svg(url, logo)), "image/svg+xml");
    }

    public async Task<IActionResult> OnPostDeleteAsync(string code, CancellationToken ct)
    {
        if (await links.GetAsync(Admin.UserId, code, time.GetUtcNow(), ct) is not { } item) return NotFound();
        SetFlash(await service.DeleteAsync(Admin, item, HttpContext.ClientIp(), ct) ? "The QR code is deleted." : "Not deleted.");
        return Redirect("/admin/qr-codes");
    }
}
