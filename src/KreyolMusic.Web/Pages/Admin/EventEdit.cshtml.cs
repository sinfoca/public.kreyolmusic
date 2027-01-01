using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/events/new and /admin/events/{id}: write or edit an event in one language, then publish it,
/// send it for review or take it offline. ?lang= edits another language of an existing event.</summary>
[RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
[RequestSizeLimit(6 * 1024 * 1024)]
public sealed class EventEditModel(CurrentAdmin current, IAdminStore store, AdminService admins, SiteRegistry sites,
    ArticleHtml html, StorageOptions storage) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Events;

    [BindProperty(SupportsGet = true, Name = "id")] public long? Id { get; set; }
    [BindProperty(SupportsGet = true, Name = "lang")] public string? EditLang { get; set; }

    [BindProperty] public string? EventTitle { get; set; }
    [BindProperty] public string Language { get; set; } = "en";
    [BindProperty] public int SiteId { get; set; }
    [BindProperty] public string Kind { get; set; } = EventKinds.Concert;
    [BindProperty] public int? ShowId { get; set; }
    [BindProperty] public bool IsOnline { get; set; }
    [BindProperty] public string? Venue { get; set; }
    [BindProperty] public string? Address { get; set; }
    [BindProperty] public string? City { get; set; }
    [BindProperty] public string? CountryCode { get; set; }
    [BindProperty] public DateOnly? Start { get; set; }
    [BindProperty] public DateOnly? End { get; set; }
    [BindProperty] public DateOnly? HeroDate { get; set; }
    [BindProperty] public DateOnly? HeroEnd { get; set; }
    [BindProperty] public string? Summary { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public string? ActionText { get; set; }
    [BindProperty] public string? ActionUrl { get; set; }
    [BindProperty] public string? XUrl { get; set; }
    [BindProperty] public string? InstagramUrl { get; set; }
    [BindProperty] public string? FacebookUrl { get; set; }
    [BindProperty] public string? TiktokUrl { get; set; }
    [BindProperty] public bool RemoveImage { get; set; }
    [BindProperty] public bool RefreshTranslations { get; set; }
    [BindProperty] public IFormFile? Image { get; set; }

    public AdminEventDraft? Existing { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<ShowOption> Shows { get; private set; } = [];
    public string? Error { get; private set; }

    /// <summary>Shown under the field they are about, after a save was refused.</summary>
    public string? EndError => Error is null ? null : AdminService.EventDatesProblem(Start, End);
    public string? HeroEndError => Error is null ? null : AdminService.HeroProblem(HeroDate, HeroEnd);
    public bool IsNew => Id is null;
    public string? ImageUrl => MediaUrls.ResolveFromStorage(storage, Existing?.MediaUrl);
    public bool EditingOriginal => Existing is null || Existing.OriginalLang is null || Existing.OriginalLang == Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            Existing = await store.EventAsync(id, Languages.IsSupported(EditLang) ? EditLang : null, ct);
            if (Existing is null) return NotFound();
            var e = Existing;
            Language = Languages.IsSupported(EditLang) ? EditLang! : e.Lang ?? e.OriginalLang ?? "en";
            if (e.Lang == Language)
            {
                EventTitle = e.Title;
                Summary = PlainText(e.Summary);
                Body = html.Clean(e.Body) ?? "";
                ActionText = e.ActionText;
            }
            SiteId = e.SiteId; Kind = EventKinds.IsValid(e.Kind) ? e.Kind : EventKinds.Concert; ShowId = e.ShowId;
            if (e.Place is { } p)
                (IsOnline, Venue, Address, City, CountryCode) = (p.IsOnline, p.Venue, p.Address, p.City, p.CountryCode);
            Start = e.Start; End = e.End; HeroDate = e.HeroDate; HeroEnd = e.HeroEnd; ActionUrl = e.ActionUrl;
            XUrl = e.XUrl; InstagramUrl = e.InstagramUrl; FacebookUrl = e.FacebookUrl; TiktokUrl = e.TiktokUrl;
        }
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? intent, CancellationToken ct)
    {
        if (Id is { } existingId)
        {
            Existing = await store.EventAsync(existingId, null, ct);
            if (Existing is null) return NotFound();
        }
        if (!Languages.IsSupported(Language)) Language = "en";
        byte[]? image = null;
        if (Image is { Length: > 0 })
        {
            using var ms = new MemoryStream();
            await Image.CopyToAsync(ms, ct);
            image = ms.ToArray();
        }
        var place = EventPlace.From(IsOnline, Venue, Address, City, CountryCode);
        var form = new EventForm
        {
            Place = place,
            PlaceIncomplete = place is null && new[] { Venue, Address, City, CountryCode }.Any(s => !string.IsNullOrWhiteSpace(s)),
            SiteId = SiteId, Kind = Kind, ShowId = Kind == EventKinds.Show ? ShowId : null, Start = Start, End = End,
            HeroDate = HeroDate, HeroEnd = HeroEnd, Lang = Language, Title = EventTitle, Summary = Summary?.Trim(), Body = Body,
            ActionText = ActionText?.Trim(), ActionUrl = ActionUrl?.Trim(), XUrl = XUrl?.Trim(), InstagramUrl = InstagramUrl?.Trim(),
            FacebookUrl = FacebookUrl?.Trim(), TiktokUrl = TiktokUrl?.Trim(),
            Action = ArticleActions.IsValid(intent) ? intent! : ArticleActions.Keep,
            RefreshTranslations = RefreshTranslations && EditingOriginal, RemoveImage = RemoveImage, Image = image,
        };
        var (eventId, outcome, problem) = await admins.SaveEventAsync(Admin, Id, form, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome == AdminOutcome.Ok)
        {
            SetFlash(form.Action switch
            {
                ArticleActions.Publish => "Published. Other languages are translated automatically within a few minutes.",
                ArticleActions.Review => "Saved and sent for review.",
                ArticleActions.Offline => "Saved and taken offline.",
                _ => "Saved.",
            });
            return Redirect($"/admin/events/{eventId}" + (Existing?.OriginalLang is { } o && o != Language ? $"?lang={Language}" : ""));
        }
        Error = problem ?? "Not saved.";
        Body = html.Clean(Body) ?? Body;
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Title = IsNew ? "New event" : "Edit event";
        Sites = await sites.AllAsync(ct);
        Shows = await store.ShowOptionsAsync(ct);
    }

    /// <summary>Short descriptions written in the current admin can hold simple HTML; the form edits plain text.</summary>
    public static string? PlainText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Contains('<')) return text;
        var plain = System.Text.RegularExpressions.Regex.Replace(text.Replace("</p>", "\n").Replace("<br>", "\n").Replace("<br/>", "\n"), "<[^>]+>", "");
        return System.Net.WebUtility.HtmlDecode(plain).Replace('\u00a0', ' ').Trim();
    }

    public string PublicUrl => Existing is null ? "#" : EventsModel.PublicUrl(Existing.EventId, Existing.OriginalLang, Existing.Title);
}
