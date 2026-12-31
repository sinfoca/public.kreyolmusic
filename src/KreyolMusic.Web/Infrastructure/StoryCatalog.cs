using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>A category or subcategory of the articles, to open with one tap.</summary>
public sealed record StoryTopic(int CategoryId, int? SubcategoryId, string Title, int ArticleCount)
{
    /// <summary>Topics with articles, the fullest first. A category that is split up shows as its parts.</summary>
    public static IReadOnlyList<StoryTopic> From(IReadOnlyList<NewsCategory> categories) =>
        categories.SelectMany(c =>
        {
            var parts = c.Subcategories.Where(s => s.ArticleCount > 0).ToList();
            return parts.Count > 1
                ? parts.Select(s => new StoryTopic(c.Id, s.Id, s.Title, s.ArticleCount))
                : [new StoryTopic(c.Id, null, c.Title, c.ArticleCount)];
        }).Where(t => t.ArticleCount > 0).OrderByDescending(t => t.ArticleCount).ToList();
}

/// <summary>Searches articles or events for people who don't know how something is written. The start of a word is enough,
/// accents don't matter, and the words may be spread over the title, the culture, the topic and the summary.</summary>
public sealed class StoryIndex<T>
{
    private sealed record Entry(T Item, int SiteId, int? CategoryId, string Title, string About, string Summary);

    private readonly List<Entry> _entries;

    /// <param name="items">In the order that equally good matches should keep.</param>
    /// <param name="about">Words that describe an item but aren't in its title: its culture, its topic, its place.</param>
    public StoryIndex(IEnumerable<T> items, Func<T, int> site, Func<T, string> title, Func<T, string?> about, Func<T, string?> summary,
        Func<T, int?>? category = null) =>
        _entries = items.Select(i => new Entry(i, site(i), category?.Invoke(i), Words(title(i)), Words(about(i)), Words(summary(i)))).ToList();

    // A space in front, so " mak" finds the start of a word.
    private static string Words(string? text) =>
        " " + SongSearch.Normalize(TextSummary.StripTags(text));

    private IEnumerable<Entry> In(int siteId, int? categoryId) =>
        _entries.Where(e => (siteId == 0 || e.SiteId == siteId) && (categoryId is null || e.CategoryId == categoryId));

    /// <summary>What matches as typed, best first.</summary>
    public IReadOnlyList<T> Find(string query, int siteId = 0, int? categoryId = null)
    {
        var words = SongSearch.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        return In(siteId, categoryId).Select(e => (e.Item, Score: Score(words, e))).Where(e => e.Score is not null)
            .OrderBy(e => e.Score).Select(e => e.Item).ToList();
    }

    /// <summary>The closest spellings in titles, cultures and topics, for when <see cref="Find"/> has nothing.</summary>
    public IReadOnlyList<T> Guess(string query, int siteId = 0, int? categoryId = null)
    {
        var q = SongSearch.Normalize(query);
        return In(siteId, categoryId).Select(e => (e.Item, Score: SongSearch.Score(q, (e.Title + e.About).Trim())))
            .Where(e => e.Score is not null).OrderBy(e => e.Score).Select(e => e.Item).ToList();
    }

    private static int? Score(string[] words, Entry e)
    {
        var total = 0;
        foreach (var w in words)
        {
            if (StoryText.Has(e.Title, w)) continue;
            // "lakay" inside "Kiltilakay"; shorter pieces turn up in too many words.
            if (w.Length > 3 && e.Title.Contains(w, StringComparison.Ordinal)) total += 1;
            else if (StoryText.Has(e.About, w)) total += 3;
            else if (StoryText.Has(e.Summary, w)) total += 6;
            else return null;
        }
        return total;
    }
}

public static class StoryText
{
    /// <summary>Whether a word starts with these letters. Chinese and Japanese have no spaces between words, so there any place counts.</summary>
    public static bool Has(string paddedText, string start) =>
        paddedText.Contains(start[0] >= 0x2E80 ? start : " " + start, StringComparison.Ordinal);

    /// <summary>A culture whose name starts almost like this: "hat" and "hati" for Haiti.</summary>
    public static bool AlmostStarts(string query, string name)
    {
        var (q, n) = (SongSearch.Normalize(query), SongSearch.Normalize(name));
        if (q.Length < 3 || n.Length < q.Length || q[0] != n[0]) return false;
        if (SongSearch.Score(q, n) is not null) return true;
        // Three letters: one may be wrong.
        return q.Length == 3 && q.Zip(n).Count(p => p.First != p.Second) <= 1;
    }
}

/// <summary>Every published article and event in one language, cached for ten minutes, so that suggesting them while someone
/// types costs no query.</summary>
public sealed class StoryCatalog(IContentRepository content, IEventRepository events, SiteRegistry sites, NewsCategories taxonomy,
    IMemoryCache cache, TimeProvider time)
{
    /// <summary>What a search found. Guessed: nothing is written as typed, these are the closest.</summary>
    public sealed record Found(IReadOnlyList<StoryTopic> Topics, IReadOnlyList<Site> Cultures, IReadOnlyList<EventSummary> Events,
        IReadOnlyList<ArticleSummary> Articles, bool Guessed)
    {
        public bool Empty => Topics.Count + Cultures.Count + Events.Count + Articles.Count == 0;
    }

    public sealed class Snapshot
    {
        private readonly StoryIndex<ArticleSummary> _articles;
        private readonly StoryIndex<EventSummary> _events;
        private readonly IReadOnlyList<Site> _sites;
        private readonly Dictionary<(int Site, int Category), int> _counts;

        internal Snapshot(IReadOnlyList<(ArticleSummary Article, NewsCategory? Category)> articles, IReadOnlyList<EventSummary> events,
            IReadOnlyList<Site> sites, DateOnly today, string lang)
        {
            _sites = sites;
            var category = articles.Where(a => a.Category is not null).ToDictionary(a => a.Article.NewsId, a => a.Category!);
            _articles = new(articles.Select(a => a.Article), a => a.SiteId, a => a.Title,
                a => Name(sites, a.SiteId) + " " + category.GetValueOrDefault(a.NewsId)?.Title, a => a.Summary,
                a => category.GetValueOrDefault(a.NewsId)?.Id);
            _events = EventIndex(events, sites, today, lang);
            _counts = articles.GroupBy(a => (a.Article.SiteId, a.Category?.Id ?? 0)).ToDictionary(g => g.Key, g => g.Count());
        }

        /// <summary>Published articles of a culture, in one category or in all.</summary>
        public int ArticleCount(int siteId, int? categoryId = null) =>
            categoryId is { } id ? _counts.GetValueOrDefault((siteId, id)) : _counts.Where(c => c.Key.Site == siteId).Sum(c => c.Value);

        /// <summary>Guesses at another spelling are only given when nothing matches as typed.</summary>
        /// <param name="within">"news" or "events" for only those, null for both.</param>
        public Found Search(string query, IReadOnlyList<StoryTopic> topics, int siteId = 0, int? categoryId = null, string? within = null)
        {
            var words = SongSearch.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return new([], [], [], [], false);
            bool Starts(string name) { var text = " " + SongSearch.Normalize(name); return words.All(w => StoryText.Has(text, w)); }
            IReadOnlyList<Site> cultures = siteId == 0 ? _sites.Where(s => Starts(s.Name)).ToList() : [];
            var foundTopics = topics.Where(t => Starts(t.Title)).ToList();
            var foundEvents = within == "news" ? [] : _events.Find(query, siteId);
            var articles = within == "events" ? [] : _articles.Find(query, siteId, categoryId);
            var exact = cultures.Count + foundTopics.Count + foundEvents.Count + articles.Count;
            // Next to nothing: a culture's name may be what they are after.
            if (siteId == 0 && cultures.Count == 0 && exact < 3 && (cultures = _sites.Where(s => StoryText.AlmostStarts(query, s.Name)).ToList()).Count > 0
                && exact > 0 && within != "events")
                articles = articles.Concat(cultures.SelectMany(s => _articles.Find(s.Name, s.SiteId, categoryId))).DistinctBy(a => a.NewsId).ToList();
            if (exact > 0) return new(foundTopics, cultures, foundEvents, articles, false);
            var q = string.Join(' ', words);
            // "hati": what Haiti has, rather than every title with a word like it.
            if (cultures.Count > 0)
                return new([], cultures, within == "news" ? [] : cultures.SelectMany(s => _events.Find(s.Name, s.SiteId)).ToList(),
                    within == "events" ? [] : cultures.SelectMany(s => _articles.Find(s.Name, s.SiteId, categoryId)).ToList(), true);
            return new(topics.Where(t => SongSearch.Score(q, SongSearch.Normalize(t.Title)) is not null).ToList(), cultures,
                within == "news" ? [] : _events.Guess(query, siteId), within == "events" ? [] : _articles.Guess(query, siteId, categoryId), true);
        }
    }

    private static string Name(IReadOnlyList<Site> sites, int siteId) => sites.FirstOrDefault(s => s.SiteId == siteId)?.Name.Trim() ?? "";

    /// <summary>Events to search through: coming ones first, soonest at the top, then the latest.</summary>
    public static StoryIndex<EventSummary> EventIndex(IEnumerable<EventSummary> events, IReadOnlyList<Site> sites, DateOnly today, string lang) =>
        new(events.OrderBy(e => e.LastDay < today).ThenBy(e => e.LastDay < today ? -e.StartsOn.DayNumber : e.StartsOn.DayNumber),
            e => e.SiteId, e => e.Title, e => $"{Name(sites, e.SiteId)} {UiText.Get(lang, "kind." + e.Kind)} {e.Place?.CityLine(lang)}", e => e.SummaryHtml);

    /// <summary>The next events, then anniversaries close by when there are few.</summary>
    public static List<(EventSummary Event, DateOnly? Anniversary)> Coming(EventCalendar.Groups groups, int count) =>
        groups.Upcoming.Select(e => (e, (DateOnly?)null))
            .Concat(groups.Anniversaries.Select(a => (a.Event, (DateOnly?)a.Anniversary))).Take(count).ToList();

    public async Task<List<(EventSummary Event, DateOnly? Anniversary)>> ComingAsync(string lang, int siteId, int count, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var all = await cache.GetOrCreateAsync($"coming-events:{siteId}:{lang}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await events.GetEventsAsync(siteId, lang, ct: ct);
        });
        return Coming(EventCalendar.Group(all!, today), count);
    }

    private readonly SemaphoreSlim _loading = new(1, 1);

    public async Task<Snapshot> GetAsync(string lang, CancellationToken ct = default)
    {
        var key = "story-catalog:" + lang;
        if (cache.TryGetValue(key, out Snapshot? known)) return known!;
        // One at a time: the first letters of several visitors must not each load everything.
        await _loading.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(key, out known)) return known!;
            // Not ct: a visitor who leaves must not stop what the next one needs too.
            return cache.Set(key, await LoadAsync(lang, CancellationToken.None), TimeSpan.FromMinutes(10));
        }
        finally { _loading.Release(); }
    }

    private async Task<Snapshot> LoadAsync(string lang, CancellationToken ct)
    {
        var found = new Dictionary<long, (ArticleSummary Article, NewsCategory? Category)>();
        async Task AddAsync(NewsCategory? category)
        {
            for (var page = 1; ; page++)
            {
                var next = await content.GetNewsPageAsync(new NewsListQuery(SiteUrls.GlobalSiteId, lang, category?.Id, Page: page, PageSize: NewsListQuery.MaxPageSize), ct);
                foreach (var a in next.Items) found.TryAdd(a.NewsId, (a, category));
                // Without a category only the total matters, unless some articles have none of the active ones.
                if (!next.HasOlder || next.Items.Count == 0 || (category is null && next.Total <= found.Count)) return;
            }
        }
        foreach (var c in (await taxonomy.ForAsync(SiteUrls.GlobalSiteId, lang, ct)).Where(c => c.ArticleCount > 0)) await AddAsync(c);
        await AddAsync(null);
        var newest = found.Values.OrderByDescending(a => a.Article.PublishedAt).ThenByDescending(a => a.Article.NewsId).ToList();
        return new Snapshot(newest, await events.GetEventsAsync(SiteUrls.GlobalSiteId, lang, ct: ct), await sites.AllAsync(ct),
            DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), lang);
    }
}
