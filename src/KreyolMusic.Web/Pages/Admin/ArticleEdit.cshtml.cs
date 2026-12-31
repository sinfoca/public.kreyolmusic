using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/articles/new and /admin/articles/{id}: write or edit an article in one language, then publish it,
/// send it for review or take it offline. ?lang= edits another language of an existing article.</summary>
[RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
[RequestSizeLimit(6 * 1024 * 1024)]
public sealed class ArticleEditModel(CurrentAdmin current, IAdminStore store, AdminService admins, SiteRegistry sites,
    NewsCategories categories, ArticleHtml html, StorageOptions storage) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.News;

    [BindProperty(SupportsGet = true, Name = "id")] public long? Id { get; set; }
    [BindProperty(SupportsGet = true, Name = "lang")] public string? EditLang { get; set; }

    [BindProperty] public string? ArticleTitle { get; set; }
    [BindProperty] public string Language { get; set; } = "en";
    [BindProperty] public int SiteId { get; set; }
    [BindProperty] public int? SubcategoryId { get; set; }
    [BindProperty] public DateOnly? HeroDate { get; set; }
    [BindProperty] public DateOnly? HeroEnd { get; set; }
    [BindProperty] public string? Summary { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public bool IsBreaking { get; set; }
    [BindProperty] public bool RemoveImage { get; set; }
    [BindProperty] public bool RefreshTranslations { get; set; }
    [BindProperty] public IFormFile? Image { get; set; }

    public AdminArticleDraft? Existing { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<NewsCategory> Categories { get; private set; } = [];
    public string? Error { get; private set; }

    /// <summary>Shown under the hero end date, after a save was refused.</summary>
    public string? HeroEndError => Error is null ? null : AdminService.HeroProblem(HeroDate, HeroEnd);
    public bool IsNew => Id is null;
    public string? ImageUrl => MediaUrls.Resolve(storage, Existing?.MediaPath);
    public bool EditingOriginal => Existing is null || Existing.OriginalLang is null || Existing.OriginalLang == Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            Existing = await store.ArticleAsync(id, Languages.IsSupported(EditLang) ? EditLang : null, ct);
            if (Existing is null) return NotFound();
            Language = Languages.IsSupported(EditLang) ? EditLang! : Existing.Lang ?? Existing.OriginalLang ?? "en";
            if (Existing.Lang == Language)
            {
                ArticleTitle = Existing.Title;
                Summary = Existing.Summary;
                Body = html.Clean(Existing.Body) ?? "";
            }
            SiteId = Existing.SiteId;
            SubcategoryId = Existing.SubcategoryId;
            HeroDate = Existing.HeroDate;
            HeroEnd = Existing.HeroEnd;
            IsBreaking = Existing.IsBreaking;
        }
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? intent, CancellationToken ct)
    {
        if (Id is { } existingId)
        {
            Existing = await store.ArticleAsync(existingId, null, ct);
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
        var form = new ArticleForm
        {
            SiteId = SiteId, SubcategoryId = SubcategoryId, Lang = Language, Title = ArticleTitle, Summary = Summary?.Trim(),
            Body = Body, HeroDate = HeroDate, HeroEnd = HeroEnd, IsBreaking = IsBreaking, Action = ArticleActions.IsValid(intent) ? intent! : ArticleActions.Keep,
            RefreshTranslations = RefreshTranslations && EditingOriginal, RemoveImage = RemoveImage, Image = image,
        };
        var (newsId, outcome, problem) = await admins.SaveArticleAsync(Admin, Id, form, HttpContext.ClientIp(), ct);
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
            return Redirect($"/admin/articles/{newsId}" + (Existing?.OriginalLang is { } o && o != Language ? $"?lang={Language}" : ""));
        }
        Error = problem ?? "Not saved.";
        Body = html.Clean(Body) ?? Body;
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Title = IsNew ? "New article" : "Edit article";
        Sites = await sites.AllAsync(ct);
        Categories = await categories.ForAsync(0, "en", ct);
    }

    public string PublicUrl => Existing is null ? "#" :
        SiteUrls.Article(Existing.OriginalLang is { } l && Languages.IsSupported(l) ? l : "en", Existing.NewsId, Slug.From(Existing.Title ?? "", "article"));
}
