using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/articles: every article with its state, culture, category, author and translations,
/// with filters and counts per state. Editing still opens the current admin's editor.</summary>
public sealed class ArticlesModel(CurrentAdmin current, IAdminStore store, SiteRegistry sites, NewsCategories categories)
    : AdminPageModel(current)
{
    public const string LegacyAdmin = "https://www.kreyolmusic.com/admin";

    protected override string? RequiredSection => AdminSections.News;

    [BindProperty(SupportsGet = true, Name = "state")] public string? State { get; set; }
    [BindProperty(SupportsGet = true, Name = "culture")] public int? Culture { get; set; }
    [BindProperty(SupportsGet = true, Name = "sub")] public int? Subcategory { get; set; }
    [BindProperty(SupportsGet = true, Name = "lang")] public string? Language { get; set; }
    [BindProperty(SupportsGet = true, Name = "q")] public string? Search { get; set; }
    [BindProperty(SupportsGet = true, Name = "from")] public DateOnly? From { get; set; }
    [BindProperty(SupportsGet = true, Name = "to")] public DateOnly? To { get; set; }
    [BindProperty(SupportsGet = true, Name = "author")] public string? Author { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNumber { get; set; } = 1;

    public AdminArticlePage Result { get; private set; } = new([], 0, 1, 25);
    public IReadOnlyDictionary<string, long> Counts { get; private set; } = new Dictionary<string, long>();
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<NewsCategory> Categories { get; private set; } = [];
    public bool Filtered => Culture is not null || Subcategory is not null || Language is not null || !string.IsNullOrWhiteSpace(Search)
        || From is not null || To is not null || !string.IsNullOrWhiteSpace(Author);

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Articles";
        if (!ArticleStates.IsValid(State)) State = null;
        if (!Languages.IsSupported(Language)) Language = null;
        Search = Trim(Search, 100);
        Author = Trim(Author, 60);
        Counts = await store.ArticleCountsAsync(ct);
        Sites = await sites.AllAsync(ct);
        Categories = await categories.ForAsync(0, "en", ct);
        Result = await store.ArticlesAsync(new AdminArticleQuery(State, Culture, Subcategory, Language, Search, From, To, Author,
            Math.Clamp(PageNumber, 1, 10_000)), ct);
    }

    private static string? Trim(string? s, int max) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();

    /// <summary>This list's address with some filters changed (null removes one), always back on page 1 unless given.</summary>
    public string Url(string? state = "", int? page = null)
    {
        var q = new List<string>();
        void Add(string k, object? v) { if (v is not null && v.ToString() is { Length: > 0 } s) q.Add($"{k}={Uri.EscapeDataString(s)}"); }
        Add("state", state == "" ? State : state);
        Add("culture", Culture); Add("sub", Subcategory); Add("lang", Language); Add("q", Search);
        Add("from", From?.ToString("yyyy-MM-dd")); Add("to", To?.ToString("yyyy-MM-dd")); Add("author", Author);
        if (page is > 1) Add("page", page);
        return "/admin/articles" + (q.Count > 0 ? "?" + string.Join("&", q) : "");
    }

    public long Count(string? state) => state is null ? Counts.Values.Sum() : Counts.GetValueOrDefault(state);

    public string PublicUrl(AdminArticle a) =>
        SiteUrls.Article(a.OriginalLang is { } l && Languages.IsSupported(l) ? l : "en", a.NewsId, Slug.From(a.Title ?? "", "article"));
}
