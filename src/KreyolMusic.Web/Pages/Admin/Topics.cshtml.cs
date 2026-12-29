using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/community/topics: the topics fans choose from when they start a thread. Admins rename, order,
/// hide and add them; a hidden topic is no longer offered, and its threads stay up.</summary>
public sealed class TopicsModel(CurrentAdmin current, ISocialStore social, AdminService admins) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Community;

    public IReadOnlyList<Topic> Topics { get; private set; } = [];

    /// <summary>The topics, then an empty one for the "add" form.</summary>
    public IEnumerable<Topic> Forms => Topics.Append(
        new Topic("", new Dictionary<string, string>(), Topics.Select(t => t.SortOrder).DefaultIfEmpty().Max() + 10, true));

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Community topics";
        Topics = await social.ListTopicsAsync(ct);
    }

    public async Task<IActionResult> OnPostAsync(string? key, Dictionary<string, string?> names, int sortOrder, bool isActive,
        CancellationToken ct)
    {
        var (outcome, problem) = await admins.SaveTopicAsync(Admin, key, names, sortOrder, isActive, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        SetFlash(outcome == AdminOutcome.Ok ? "Saved." : problem ?? "Not saved.");
        return Redirect("/admin/community/topics");
    }
}
