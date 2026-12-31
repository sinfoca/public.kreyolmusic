using KreyolMusic.Core.Links;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/qr-codes (owners only): every QR code with its scans, newest first.</summary>
public sealed class QrCodesModel(CurrentAdmin current, IShortLinkStore links, ShortLinkPages pages, TimeProvider time) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    public IReadOnlyList<ShortLink> Items { get; private set; } = [];
    public bool IsTemporary => pages.IsTemporary;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "QR codes";
        Items = await links.ListAsync(Admin.UserId, time.GetUtcNow(), ct);
    }

    public static string Scans(long n) => n == 1 ? "1 scan" : $"{n:N0} scans";
}
