using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.MemberEvents;

/// <summary>/{lang}/account/events/edit[/{id}]: submits a new event or changes one of the member's; both await review.</summary>
[Authorize]
[RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
[RequestSizeLimit(6 * 1024 * 1024)]
public sealed class EditModel(IMemberEventStore events, MemberEventService service, SiteRegistry sites, CurrentFan current,
    IFanStore fans, TimeProvider time) : SitePageModel
{
    [BindProperty] public string Kind { get; set; } = MemberEventRules.Event;
    [BindProperty] public int SiteId { get; set; }
    [BindProperty] public DateOnly? Start { get; set; }
    [BindProperty] public DateOnly? End { get; set; }
    [BindProperty] public bool IsOnline { get; set; }
    [BindProperty] public string? Venue { get; set; }
    [BindProperty] public string? Address { get; set; }
    [BindProperty] public string? City { get; set; }
    [BindProperty] public string? CountryCode { get; set; }
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Summary { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public string? ActionText { get; set; }
    [BindProperty] public string? ActionUrl { get; set; }
    [BindProperty] public IFormFile? Image { get; set; }
    [BindProperty] public bool RemoveImage { get; set; }

    public MemberEvent? Existing { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public string? Error { get; private set; }
    public DateOnly Today { get; private set; }

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        if (Existing is { } e)
        {
            (Kind, SiteId, Start, End, Title, Summary, Body, ActionText, ActionUrl) =
                (e.Kind == MemberEventRules.Cultural ? e.Kind : MemberEventRules.Event, e.SiteId, e.Start, e.End, e.Title, e.Summary,
                 e.Body, e.ActionText, e.ActionUrl);
            if (e.Place is { } p)
                (IsOnline, Venue, Address, City, CountryCode) = (p.IsOnline, p.Venue, p.Address, p.City, p.CountryCode);
        }
        else if (await current.GetAsync(ct) is { } me)
        {
            // A new event starts with the fan's own culture and town.
            SiteId = me.SiteId ?? 0;
            var home = await fans.GetLocationAsync(me.MemberId, ct);
            (City, CountryCode) = (home.City, home.CountryCode);
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        byte[]? image = null;
        if (Image is { Length: > 0 })
        {
            if (Image.Length > MemberEventRules.MaxImageBytes) { Error = T("myEvents.bad.image"); return Page(); }
            using var ms = new MemoryStream();
            await Image.CopyToAsync(ms, ct);
            image = ms.ToArray();
        }
        var siteId = SiteId > 0 && Sites.Any(s => s.SiteId == SiteId) ? SiteId : 0;
        var lang = Existing?.Lang is { } l && Languages.IsSupported(l) ? l : Lang;
        var (_, outcome, field) = await service.SaveAsync(User.MemberId()!.Value, id, new MemberEventForm
        {
            SiteId = siteId, Kind = Kind, Start = Start, End = End, Lang = lang, Title = Title, Summary = Summary, Body = Body,
            ActionText = ActionText, ActionUrl = ActionUrl,
            Place = EventPlace.From(IsOnline, Venue, Address, City, CountryCode), Image = image, RemoveImage = RemoveImage,
        }, ct);
        switch (outcome)
        {
            case MemberEventOutcome.Ok:
                TempData["events.flash"] = T(id is null ? "myEvents.sent" : "myEvents.resent");
                return Redirect(SiteUrls.MyEvents(Lang));
            case MemberEventOutcome.NotFound: return NotFound();
            case MemberEventOutcome.NotAllowed: return Redirect(SiteUrls.Join(Lang));
            case MemberEventOutcome.TooMany: Error = T("myEvents.tooMany", MemberEventRules.MaxPending); return Page();
        }
        Error = T("myEvents.bad." + (field ?? "title"));
        return Page();
    }

    private async Task<IActionResult?> GuardAsync(long? id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (id is { } eventId)
        {
            Existing = await events.GetAsync(me.MemberId, eventId, ct);
            if (Existing is null) return NotFound();
        }
        Sites = await sites.AllAsync(ct);
        Today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        Meta = new PageMeta
        {
            Title = T(Existing is null ? "myEvents.add" : "myEvents.edit") + " | Kreyol Music",
            CanonicalPath = SiteUrls.MyEventEdit(Lang, id), NoIndex = true,
        };
        return null;
    }
}
