using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Community;

/// <summary>/{lang}/community/{id}/{slug}: one thread with its reactions and replies.
/// Inactive threads are shown only to their author and to moderators.</summary>
public sealed class ThreadModel(SocialService social, CurrentFan current, SocialBlockLoader loader, ISocialStore store) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }

    public CommunityThread Thread { get; private set; } = null!;
    public Topic? Topic { get; private set; }
    public SocialBlock Social { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var thread = await social.GetVisibleThreadAsync(Id, await current.GetAsync(ct), ct);
        if (thread is null) return NotFound();

        var path = SiteUrls.Thread(Lang, thread.ThreadId, Core.Routing.Slug.From(thread.Title, "thread"));
        if (!string.Equals(Request.Path.Value, path, StringComparison.Ordinal))
            return RedirectPermanent(path + Request.QueryString);

        Thread = thread;
        if (thread.TopicKey is not null)
            Topic = (await store.ListTopicsAsync(ct)).FirstOrDefault(t => t.Key == thread.TopicKey);
        Social = await loader.LoadAsync(Lang, TargetType.Thread, thread.ThreadId, path, "community.replies.title",
            TempData[SocialBlock.FlashKey] as string, ct);

        var text = thread.Body.Length > 160 ? thread.Body[..157].TrimEnd() + "…" : thread.Body;
        Meta = new PageMeta
        {
            Title = $"{thread.Title} | {T("community.title")} | Kreyol Music",
            Description = text.ReplaceLineEndings(" "),
            // The thread is written in one language; that version is the one to index.
            CanonicalPath = SiteUrls.Thread(thread.Lang, thread.ThreadId, Core.Routing.Slug.From(thread.Title, "thread")),
            NoIndex = !thread.IsActive,
        };
        return Page();
    }
}
