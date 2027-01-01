using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/todo: everything that waits for an answer, in one list. ?kind= shows one kind, ?item= opens one.
/// Answering one opens the next.</summary>
public sealed class TodoModel(CurrentAdmin current, AdminQueue queue, ISocialStore social, IAdminStore store) : AdminPageModel(current)
{
    [BindProperty(SupportsGet = true, Name = "kind")] public string? Kind { get; set; }

    public WaitingCounts Counts { get; private set; } = new();
    public IReadOnlyList<string> Kinds { get; private set; } = [];
    public IReadOnlyList<TodoItem> Items { get; private set; } = [];
    public TodoItem? Open { get; private set; }
    public int Position { get; private set; }
    public TodoItem? Next { get; private set; }
    public string? Body => queue.Body;
    public Poll? Poll { get; private set; }
    /// <summary>Past events that still wait. They can all be taken offline at once.</summary>
    public long StaleEvents { get; private set; }
    public IReadOnlyList<string> Problems => queue.Problems;
    public string? Refused { get; private set; }

    public async Task OnGetAsync(string? item, CancellationToken ct)
    {
        Title = "To do";
        Refused = TempData["admin.todo.problem"] as string;
        Counts = await queue.CountsAsync(Admin, ct);
        // To check, Music and Artists often have nothing waiting, so their tabs show only when they do.
        Kinds = TodoKinds.For(Admin).Where(k => k is not (TodoKinds.Checks or TodoKinds.Music or TodoKinds.Artists) || Counts.For(k) > 0 || k == Kind).ToList();
        if (Kind is not null && !Kinds.Contains(Kind)) Kind = null;
        Items = await queue.ItemsAsync(Admin, Kind, ct);
        if (Items.Count > 0)
        {
            Position = Math.Max(0, IndexOf(Items, item));
            Open = await queue.WithTextAsync(Items[Position], ct);
            Next = Items.Count > 1 ? Items[(Position + 1) % Items.Count] : null;
            if (Open.Post is { Kind: "thread" } t) Poll = (await social.GetPollsAsync([t.Id], null, ct)).GetValueOrDefault(t.Id);
        }
        if (Kind is null or TodoKinds.Events && Counts.Events > 0) StaleEvents = (await store.EventHealthAsync(queue.Today, ct)).Stale;
    }

    public async Task<IActionResult> OnPostAsync(string? item, string? answer, CancellationToken ct)
    {
        if (Kind is not null && !TodoKinds.For(Admin).Contains(Kind)) Kind = null;
        if (answer is not ("yes" or "no")) return BadRequest();
        var items = await queue.ItemsAsync(Admin, Kind, ct);
        var at = IndexOf(items, item);
        if (at < 0)
        {
            TempData["admin.todo.problem"] = "That one no longer waits. Someone else may have answered it.";
            return Redirect(Url(null));
        }
        var it = items[at];
        if (answer == "yes" ? it.Yes is null : it.No is null) return BadRequest();
        var (outcome, problem) = await queue.AnswerAsync(Admin, it, answer == "yes", HttpContext.ClientIp(), ct);
        if (outcome != AdminOutcome.Ok)
        {
            TempData["admin.todo.problem"] = $"“{it.Title}” was not saved. {problem ?? "Try again in a moment."}" + (problem is null ? "" : " Open it to fix this.");
            return Redirect(Url(it.Key));
        }
        SetFlash($"{Done(answer == "yes" ? it.Yes : it.No!)}: {it.Title}");
        return Redirect(Url(at + 1 < items.Count ? items[at + 1].Key : null));
    }

    private static int IndexOf(IReadOnlyList<TodoItem> items, string? key)
    {
        for (var i = 0; i < items.Count; i++) if (items[i].Key == key) return i;
        return -1;
    }

    private static string Done(string answer) => answer switch
    {
        "Approve" => "Approved", "Publish" => "Published", "Refuse" => "Refused", "Suspend" => "Suspended",
        "Looks good" or "Nothing wrong" => "Checked", "Keep it" => "Kept", "Take down" => "Taken down", _ => "Taken offline",
    };

    public new string Url(string? item) => UrlFor(Kind, item);
    public static string UrlFor(string? kind, string? item = null)
    {
        var q = string.Join("&", new[] { kind is null ? null : "kind=" + kind, item is null ? null : "item=" + Uri.EscapeDataString(item) }.OfType<string>());
        return "/admin/todo" + (q == "" ? "" : "?" + q);
    }
}
