using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Community;

/// <summary>/{lang}/community: the fans' social page. Anyone can read active threads; signed-in
/// fans can start one. New threads stay inactive until a moderator activates them.</summary>
public sealed class IndexModel(ISocialStore store, SocialService social, CurrentFan current, SiteRegistry sites)
    : SitePageModel
{
    public const int PageSize = 30;

    [BindProperty(SupportsGet = true, Name = "page")] public int PageNumber { get; set; } = 1;
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public int? SiteId { get; set; }

    public IReadOnlyList<CommunityThread> Threads { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public Member? Me { get; private set; }
    public bool HasMore { get; private set; }
    public string? Error { get; private set; }
    public string? Flash { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
        Flash = TempData[SocialBlock.FlashKey] as string;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (User.MemberId() is not { } memberId) return Challenge();
        var siteId = SiteId is > 0 && await sites.FindAsync(SiteId.Value, ct) is not null ? SiteId : null;
        var result = await social.StartThreadAsync(memberId, Title, Body, Lang, siteId, ct);
        if (result.Ok)
        {
            TempData[SocialBlock.FlashKey] = T("social.sentForReview");
            var t = result.Value!;
            return Redirect(SiteUrls.Thread(Lang, t.ThreadId, Slug.From(t.Title, "thread")));
        }
        Error = result.Outcome switch
        {
            SocialOutcome.Invalid => T("community.titleInvalid"),
            SocialOutcome.TooMany => T("social.tooMany"),
            SocialOutcome.Suspended => T("social.suspended"),
            _ => T("social.completeProfile"),
        };
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        PageNumber = Math.Clamp(PageNumber, 1, 1000);
        Me = await current.GetAsync(ct);
        var rows = await store.ListThreadsAsync(Me?.MemberId, null, PageSize + 1, (PageNumber - 1) * PageSize, ct);
        HasMore = rows.Count > PageSize;
        Threads = rows.Take(PageSize).ToList();
        Sites = await sites.AllAsync(ct);
        var meta = new PageMeta
        {
            Title = T("community.title") + " | Kreyol Music",
            Description = T("community.lead"),
            CanonicalPath = SiteUrls.Community(Lang) + (PageNumber > 1 ? $"?page={PageNumber}" : ""),
        };
        AddLanguageAlternates(meta, SiteUrls.Community);
        Meta = meta;
    }
}
