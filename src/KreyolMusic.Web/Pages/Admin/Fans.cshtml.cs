using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/fans: every fan, a search, and who is limited or was ever warned.</summary>
public sealed class FansModel(CurrentAdmin current, IFanAccountStore fans, TimeProvider time) : AdminPageModel(current)
{
    public const int PageSize = 50;
    protected override string? RequiredSection => AdminSections.Community;

    [BindProperty(SupportsGet = true, Name = "q")] public string? Query { get; set; }
    [BindProperty(SupportsGet = true, Name = "show")] public string? Show { get; set; }
    public int PageNumber { get; private set; } = 1;
    public IReadOnlyList<FanAccount> Fans { get; private set; } = [];
    public bool HasMore { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Fan accounts";
        Query = Query?.Trim() is { Length: > 0 } q ? q[..Math.Min(q.Length, 100)] : null;
        if (Show is not ("limited" or "warned")) Show = null;
        PageNumber = int.TryParse(Request.Query["page"], out var page) ? Math.Clamp(page, 1, 10000) : 1;
        var rows = await fans.ListAsync(Admin.UserId, Query, Show, time.GetUtcNow(), PageSize + 1, (PageNumber - 1) * PageSize, ct);
        HasMore = rows.Count > PageSize;
        Fans = rows.Take(PageSize).ToList();
    }

    public string Url(string? show, int page = 1)
    {
        var parts = new[] { show is null ? null : "show=" + show, Query is null ? null : "q=" + Uri.EscapeDataString(Query), page > 1 ? "page=" + page : null }.OfType<string>().ToList();
        return "/admin/fans" + (parts.Count == 0 ? "" : "?" + string.Join('&', parts));
    }
}
