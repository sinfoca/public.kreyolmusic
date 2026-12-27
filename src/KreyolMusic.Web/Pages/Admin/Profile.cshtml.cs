using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/profile: the signed-in admin's own profile and preferences (display name, photo, bio, language,
/// community and the article digest email), like "Profile &amp; preferences" on the current kreyolmusic.com admin.
/// Every admin can open it; it changes only their own profile.</summary>
[RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
[RequestSizeLimit(6 * 1024 * 1024)]
public sealed class ProfileModel(CurrentAdmin current, IProfileAdminStore store, ProfileAdminService profiles, SiteRegistry sites,
    StorageOptions storage) : AdminPageModel(current)
{
    [BindProperty] public string? DisplayName { get; set; }
    [BindProperty] public string? Bio { get; set; }
    [BindProperty] public string Language { get; set; } = Languages.Default;
    [BindProperty] public int SiteId { get; set; }
    [BindProperty] public bool NotifyArticles { get; set; }
    [BindProperty] public bool RemoveAvatar { get; set; }
    [BindProperty] public IFormFile? Avatar { get; set; }

    public AdminProfile? Profile { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public string? Error { get; private set; }
    public string? AvatarUrl => MediaUrls.ResolveFromStorage(storage, Profile?.AvatarUrl);
    public string Initial => (Profile?.DisplayName ?? Admin.DisplayName).Trim() is { Length: > 0 } n ? n[..1].ToUpperInvariant() : "?";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Profile = await store.ProfileAsync(Admin.UserId, ct);
        if (Profile is null) return NotFound();
        DisplayName = Profile.DisplayName;
        Bio = Profile.Bio;
        Language = Languages.IsSupported(Profile.Language) ? Profile.Language : Languages.Default;
        SiteId = Profile.SiteId;
        NotifyArticles = Profile.NotifyArticles;
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Profile = await store.ProfileAsync(Admin.UserId, ct);
        if (Profile is null) return NotFound();
        byte[]? image = null;
        if (Avatar is { Length: > 0 })
        {
            using var ms = new MemoryStream();
            await Avatar.CopyToAsync(ms, ct);
            image = ms.ToArray();
        }
        var form = new ProfileForm
        {
            DisplayName = DisplayName, Bio = Bio, Language = Language, SiteId = SiteId, NotifyArticles = NotifyArticles,
            RemoveAvatar = RemoveAvatar, Avatar = image,
        };
        var (outcome, problem) = await profiles.SaveAsync(Admin, form, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome == AdminOutcome.Ok)
        {
            SetFlash("Your profile is saved.");
            return Redirect("/admin/profile");
        }
        Error = problem ?? "Not saved.";
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Title = "My profile";
        Sites = await sites.AllAsync(ct);
    }

    public string AccessSummary => Admin.IsOwner
        ? "Owner: you can manage every section and the other admins."
        : Admin.Sections.Count == 0
            ? "No sections yet. Ask an owner to give you access."
            : "You can manage " + string.Join(", ", AdminSections.All.Where(Admin.Sections.Contains).Select(AdminSections.Label)) + ".";
}
