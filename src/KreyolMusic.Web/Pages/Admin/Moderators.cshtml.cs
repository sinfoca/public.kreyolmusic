using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/moderators (owners only): who moderates the site, and a search to make a fan a moderator.</summary>
public sealed class ModeratorsModel(CurrentAdmin current, IModeratorStore store, ModeratorService moderators) : AdminPageModel(current)
{
    public const int MinQueryLength = 2;
    public const int MaxResults = 20;

    protected override bool RequiresOwner => true;

    [BindProperty(SupportsGet = true, Name = "q")] public string? Query { get; set; }

    public IReadOnlyList<ModeratorAccount> Moderators { get; private set; } = [];
    /// <summary>Null when nothing was searched.</summary>
    public IReadOnlyList<ModeratorAccount>? Results { get; private set; }
    public bool HasMore { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Moderators";
        Moderators = await store.ListAsync(Admin.UserId, ct);
        Query = Clean(Query);
        if (Query is null || Query.Length < MinQueryLength) return;
        var found = await store.SearchAsync(Admin.UserId, Query, MaxResults + 1, ct);
        HasMore = found.Count > MaxResults;
        Results = found.Take(MaxResults).ToList();
    }

    public async Task<IActionResult> OnPostAsync(Guid memberId, bool moderator, CancellationToken ct)
    {
        var (outcome, name) = await moderators.SetAsync(Admin, memberId, moderator, HttpContext.ClientIp(), ct);
        name ??= "This fan";
        SetFlash(outcome switch
        {
            ModeratorOutcome.Ok => moderator ? $"{name} is now a moderator." : $"{name} is no longer a moderator.",
            ModeratorOutcome.Unchanged => moderator ? $"{name} is already a moderator." : $"{name} is not a moderator.",
            ModeratorOutcome.NotFound => "Not saved: that fan account is no longer active.",
            _ => "Not saved.",
        });
        var q = Clean(Query);
        return Redirect("/admin/moderators" + (q is null ? "" : "?q=" + Uri.EscapeDataString(q)));
    }

    private static string? Clean(string? q)
    {
        q = q?.Trim();
        return string.IsNullOrEmpty(q) ? null : q.Length > 100 ? q[..100] : q;
    }
}
