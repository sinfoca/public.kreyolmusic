namespace KreyolMusic.Core.Routing;

/// <summary>The one place that builds public URLs. Pages, sitemaps, share buttons, canonical
/// and hreflang tags all call this, so they can never disagree.
/// Global site (site_id 0): /{lang}/...   Culture sites (site_id 1+): /{siteId}/{lang}/...</summary>
public static class SiteUrls
{
    public const int GlobalSiteId = 0;

    public static string Home(string lang) => $"/{lang}";

    public static string CultureHome(int siteId, string lang) =>
        siteId == GlobalSiteId ? Home(lang) : $"/{siteId}/{lang}";

    /// <summary>/{lang}/news, optionally for one culture, category and subcategory:
    /// /{siteId}/{lang}/news/category/{categoryId}/subcategory/{subcategoryId}.
    /// A subcategory needs its category; paging and search stay in the query string.</summary>
    public static string NewsList(string lang, int siteId = GlobalSiteId, int? categoryId = null, int? subcategoryId = null)
    {
        var path = siteId == GlobalSiteId ? $"/{lang}/news" : $"/{siteId}/{lang}/news";
        if (categoryId is null) return path;
        path += $"/category/{categoryId}";
        return subcategoryId is null ? path : path + $"/subcategory/{subcategoryId}";
    }

    public static string Article(string lang, long newsId, string slug) => $"/{lang}/news/{newsId}/{slug}";

    public static string SignIn(string lang) => $"/{lang}/sign-in";
    public static string SignInVerify(string lang) => $"/{lang}/sign-in/verify";
    public static string Join(string lang) => $"/{lang}/join";
    public static string Account(string lang) => $"/{lang}/account";
    /// <summary>The emails a fan gets, on or off.</summary>
    /// <summary>The fan's credits: balance, promotions, packs and history.</summary>
    public static string Credits(string lang) => $"/{lang}/account/credits";
    public static string AccountEmails(string lang) => $"/{lang}/account/emails";
    /// <summary>The unsubscribe link in an email: works without signing in. list: "alerts", "weekly" or "replies".</summary>
    public static string EmailStop(string lang, Guid key, string list) => $"/{lang}/email/stop/{key}/{list}";
    public static string CultureFollow(int siteId, string lang) => $"/{siteId}/{lang}/follow";
    public static string AccountData(string lang) => $"/{lang}/account/data";
    /// <summary>A fan's avatar: their photo, or a circle with their initial.</summary>
    public static string Avatar(Guid memberId) => $"/fans/avatar/{memberId:N}";
    /// <summary>A fan's public page. Without a name the address redirects to the full one.</summary>
    public static string Fan(string lang, Guid memberId, string? name = null) =>
        $"/{lang}/fans/{memberId:N}" + (name is null ? "" : "/" + Slug.From(name, "fan"));
    /// <summary>Where the Follow and Block buttons of a fan post to. act: "follow" or "block".</summary>
    public static string FanAct(string lang, Guid memberId, string act) => $"/{lang}/fans/{memberId:N}/do/{act}";
    /// <summary>The form to report a "comment", a "thread" or a "fan". back: the page to return to.</summary>
    public static string Report(string lang, string kind, string id, string? back = null) =>
        $"/{lang}/report/{kind}/{id}" + (back is null ? "" : "?back=" + Uri.EscapeDataString(back));
    /// <summary>What a fan's own page shows, and who they blocked.</summary>
    public static string AccountPage(string lang) => $"/{lang}/account/page";
    public static string Notifications(string lang) => $"/{lang}/account/notifications";
    /// <summary>Marks one as seen and goes to what it is about.</summary>
    public static string NotificationOpen(string lang, long id) => $"/{lang}/account/notifications/{id}";
    public static string AccountDelete(string lang) => $"/{lang}/account/delete";
    public static string SignOut(string lang) => $"/{lang}/sign-out";

    public static string Events(string lang, int siteId = GlobalSiteId) =>
        siteId == GlobalSiteId ? $"/{lang}/events" : $"/{siteId}/{lang}/events";
    /// <summary>The events page narrowed by kind (?kind=show), by date (?when=week, month or past) or by words (?q=).</summary>
    public static string EventsFiltered(string lang, int siteId, string? kind, string? when, string? search = null)
    {
        var query = string.Join("&", new[]
        {
            kind is null ? null : $"kind={Uri.EscapeDataString(kind)}", when is null ? null : $"when={when}",
            string.IsNullOrWhiteSpace(search) ? null : $"q={Uri.EscapeDataString(search)}",
        }.OfType<string>());
        return Events(lang, siteId) + (query.Length > 0 ? "?" + query : "");
    }
    public static string Event(string lang, long eventId, string slug) => $"/{lang}/events/{eventId}/{slug}";

    /// <summary>/{lang}/artists or /{siteId}/{lang}/artists, optionally /type/{roleId}.</summary>
    public static string Artists(string lang, int siteId = GlobalSiteId, int? roleId = null)
    {
        var path = siteId == GlobalSiteId ? $"/{lang}/artists" : $"/{siteId}/{lang}/artists";
        return roleId is null ? path : path + $"/type/{roleId}";
    }
    public static string Artist(string lang, int artistId, string slug) => $"/{lang}/artists/{artistId}/{slug}";
    public static string ArtistFollow(string lang, int artistId) => $"/{lang}/artists/{artistId}/follow";

    public static string Music(string lang) => $"/{lang}/music";
    /// <summary>What the music search boxes show while someone types. labelId 0 = every label.</summary>
    public static string MusicSuggest(string lang, int labelId = 0) =>
        $"/{lang}/music/suggest" + (labelId == 0 ? "" : $"?label={labelId}");
    public static string Label(string lang, int labelId, string slug) => $"/{lang}/music/labels/{labelId}/{slug}";

    /// <summary>A release; with a track number the page opens on that track and plays it.</summary>
    public static string Release(string lang, long releaseId, string slug, int? track = null) =>
        $"/{lang}/music/releases/{releaseId}/{slug}" + (track is null ? "" : $"?track={track}");

    /// <summary>The fans' playlists that were approved for everyone.</summary>
    public static string Playlists(string lang) => $"/{lang}/playlists";
    /// <summary>A playlist; with a number the page opens on that song and plays on from there.</summary>
    public static string Playlist(string lang, long playlistId, string slug, int? track = null) =>
        $"/{lang}/playlists/{playlistId}/{slug}" + (track is null ? "" : $"?track={track}");
    /// <summary>Asks which playlist a song goes into. back: the page to return to (its album when left out).</summary>
    public static string PlaylistAdd(string lang, int trackId, string? back = null) =>
        $"/{lang}/playlists/add?track={trackId}" + (back is null ? "" : $"&back={Uri.EscapeDataString(back)}");
    /// <summary>"Start from this playlist": a visitor picks its songs for a list of their own.</summary>
    public static string PlaylistCopy(string lang, long playlistId) => $"/{lang}/playlists/copy?from={playlistId}";
    public static string MyPlaylists(string lang) => $"/{lang}/account/playlists";
    public static string PlaylistEdit(string lang, long? playlistId = null) =>
        $"/{lang}/account/playlists/edit" + (playlistId is { } id ? $"/{id}" : "");
    /// <summary>The songs to choose from on the edit page, alone: playlist-edit.js loads them while the fan types.</summary>
    public static string PlaylistSongs(string lang, long playlistId) => $"/{lang}/account/playlists/songs/{playlistId}";
    public static string PlaylistModeration(string lang) => $"/{lang}/moderation/playlists";

    /// <summary>/{lang}/shows, or one culture's: /{siteId}/{lang}/shows.</summary>
    public static string Shows(string lang, int siteId = GlobalSiteId) =>
        siteId == GlobalSiteId ? $"/{lang}/shows" : $"/{siteId}/{lang}/shows";
    public static string Show(string lang, int showId, string slug) => $"/{lang}/shows/{showId}/{slug}";

    /// <summary>/{lang}/contributors, optionally filtered by type (?type=dj).</summary>
    public static string Contributors(string lang, string? type = null) =>
        type is null ? $"/{lang}/contributors" : $"/{lang}/contributors?type={Uri.EscapeDataString(type)}";
    public static string Contributor(string lang, Guid profileId, string slug) =>
        $"/{lang}/contributors/{profileId:D}/{slug}";

    /// <summary>Every culture: /{lang}/cultures.</summary>
    public static string Cultures(string lang) => $"/{lang}/cultures";

    public static string About(string lang) => $"/{lang}/about";
    /// <summary>The one link for the social profiles.</summary>
    public static string Links(string lang) => $"/{lang}/links";
    public static string TermsOfUse(string lang) => $"/{lang}/terms-of-use";
    public static string PrivacyPolicy(string lang) => $"/{lang}/privacy-policy";
    public static string UserAgreements(string lang) => $"/{lang}/user-agreements";
    public static string CommunityGuidelines(string lang) => $"/{lang}/community-guidelines";

    public static string Radio(string lang) => $"/{lang}/radio";
    /// <summary>The small pop-out player window, which keeps playing while the visitor browses.</summary>
    public static string RadioPlayer(string lang) => $"/{lang}/radio/player";

    /// <summary>Site search: /{lang}/search?q=…</summary>
    public static string Search(string lang, string? query = null) =>
        string.IsNullOrWhiteSpace(query) ? $"/{lang}/search" : $"/{lang}/search?q={Uri.EscapeDataString(query)}";

    /// <summary>What the site, article and event search boxes show while someone types, and before. within: "news" or "events" for
    /// those pages' boxes, which only list what their own search finds.</summary>
    public static string SearchSuggest(string lang, string? within = null, int siteId = GlobalSiteId)
    {
        var query = string.Join("&", new[] { within is null ? null : $"in={within}", siteId > 0 ? $"site={siteId}" : null }.OfType<string>());
        return $"/{lang}/search/suggest" + (query.Length > 0 ? "?" + query : "");
    }

    public static string Community(string lang) => $"/{lang}/community";
    /// <summary>The community page for one topic, one culture, or both: /{lang}/community?topic=food&amp;culture=1</summary>
    public static string Community(string lang, string? topic, int? siteId, int page = 1)
    {
        var query = string.Join("&", new[]
        {
            topic is null ? null : $"topic={topic}", siteId is > 0 ? $"culture={siteId}" : null, page > 1 ? $"page={page}" : null,
        }.OfType<string>());
        return Community(lang) + (query.Length > 0 ? "?" + query : "");
    }
    /// <summary>The Kreyol Music online store (Ecwid).</summary>
    public static string Shop(string lang) => $"/{lang}/store";
    public static string Thread(string lang, long threadId, string slug) => $"/{lang}/community/{threadId}/{slug}";

    /// <summary>The picture shown when a thread is shared. The version only makes apps fetch a changed one.</summary>
    public static string ThreadPicture(long threadId, string version) => $"/community/{threadId}/share.png?v={version}";

    /// <summary>Where comment and reaction forms post to (a news article, event or thread).</summary>
    public static string SocialAction(string lang, string targetType, long targetId, string action) =>
        $"/{lang}/social/{targetType}/{targetId}/{action}";

    /// <summary>JSON feed of approved comments and reaction counts, polled for live updates.</summary>
    public static string SocialFeed(string targetType, long targetId) => $"/api/social/{targetType}/{targetId}";

    public static string Moderation(string lang) => $"/{lang}/moderation";
    public static string StoreModeration(string lang) => $"/{lang}/moderation/stores";

    /// <summary>The business directory, optionally for one culture.</summary>
    /// <summary>The business directory: /{lang}/marketplace, or /{siteId}/{lang}/businesses inside a culture.</summary>
    public static string Marketplace(string lang, int? siteId = null) =>
        siteId is > 0 ? $"/{siteId}/{lang}/businesses" : $"/{lang}/marketplace";

    /// <summary>The directory for one category or subcategory: /{lang}/marketplace/{category}[/{subcategory}]
    /// (/{siteId}/{lang}/businesses/… inside a culture), with optional country, city, way to buy and words (?country=, ?city=, ?way=, ?q=).</summary>
    public static string MarketCategory(string lang, string? category, string? subcategory = null, int? siteId = null,
        string? country = null, string? search = null, string? city = null, string? way = null,
        bool verified = false, bool bestRated = false)
    {
        var path = Marketplace(lang, siteId) + (category is null ? "" : $"/{category}" + (subcategory is null ? "" : $"/{subcategory}"));
        var q = new List<string>();
        if (!string.IsNullOrEmpty(country)) q.Add($"country={country}");
        if (!string.IsNullOrEmpty(country) && !string.IsNullOrWhiteSpace(city)) q.Add($"city={Uri.EscapeDataString(city.Trim())}");
        if (!string.IsNullOrEmpty(way)) q.Add($"way={way}");
        if (verified) q.Add("verified=true");
        if (bestRated) q.Add("sort=rated");
        if (!string.IsNullOrWhiteSpace(search)) q.Add($"q={Uri.EscapeDataString(search.Trim())}");
        return q.Count == 0 ? path : path + "?" + string.Join("&", q);
    }

    /// <summary>Counts the visitor, then sends them on to one of a business's contact details
    /// (website, booking, menu, whatsapp, address).</summary>
    public static string BusinessGo(string lang, long storeId, string field) => $"/{lang}/marketplace/{storeId}/go/{field}";
    /// <summary>A business page: /{lang}/marketplace/{id}/{slug}, or /{siteId}/{lang}/businesses/{id}/{slug} inside a culture.</summary>
    public static string Store(string lang, long storeId, string slug, int? siteId = null) => $"{Marketplace(lang, siteId)}/{storeId}/{slug}";

    /// <summary>Where a member grades a business, and where they tell the team about a problem with it (or with one of its reviews).
    /// Two segments, so that they can never be a business's own name.</summary>
    public static string StoreReviewNew(string lang, long storeId) => $"/{lang}/marketplace/{storeId}/review/new";
    public static string StoreReport(string lang, long storeId, long? reviewId = null) =>
        $"/{lang}/marketplace/{storeId}/report/new" + (reviewId is { } r ? $"?review={r}" : "");
    /// <summary>The owner's pages: ask for the badge, and answer reviews.</summary>
    public static string StoreVerify(string lang, long storeId) => $"/{lang}/account/stores/{storeId}/verify";
    public static string StoreReviews(string lang, long storeId) => $"/{lang}/account/stores/{storeId}/reviews";

    /// <summary>Counts the visit, then sends the shopper on to the store's own shop.</summary>
    public static string StoreVisit(string lang, long storeId) => $"/{lang}/marketplace/{storeId}/visit";

    /// <summary>A store's logo; the version busts caches when the owner changes it.</summary>
    public static string StoreLogo(long storeId, DateTimeOffset version) => $"/market/logo/{storeId}?v={version.ToUnixTimeSeconds()}";
    public static string StorePhoto(long photoId) => $"/market/photo/{photoId}";
    public static string MyStores(string lang) => $"/{lang}/account/stores";
    /// <summary>The daily culture quiz.</summary>
    public static string Quiz(string lang) => $"/{lang}/quiz";
    public static string Contests(string lang) => $"/{lang}/contests";
    public static string Contest(string lang, long contestId, string slug) => $"/{lang}/contests/{contestId}/{slug}";
    public static string ContestEnter(string lang, long contestId) => $"/{lang}/contests/{contestId}/enter";
    public static string ContestRules(string lang, long contestId) => $"/{lang}/contests/{contestId}/rules";
    /// <summary>A contest's photo or a partner's logo.</summary>
    public static string ContestImage(Guid imageId) => $"/contests/images/{imageId:N}";
    /// <summary>The picture to post on social media. shape: "square" or "wide". The version only makes apps fetch a changed one.</summary>
    public static string ContestPicture(long contestId, string lang, string shape, DateTimeOffset version) =>
        $"/contests/{contestId}/{lang}-{shape}.png?v={version.ToUnixTimeSeconds()}";
    /// <summary>Where a winner answers the question and gives their address.</summary>
    public static string Prize(string lang, Guid winnerId) => $"/{lang}/account/prizes/{winnerId:N}";
    public static string EventGoing(string lang, long eventId) => $"/{lang}/events/{eventId}/going";
    public static string MyEvents(string lang) => $"/{lang}/account/events";
    public static string MyEventEdit(string lang, long? eventId = null) =>
        $"/{lang}/account/events/edit" + (eventId is { } id ? $"/{id}" : "");
    public static string StoreEdit(string lang, long? storeId = null) =>
        $"/{lang}/account/stores/edit" + (storeId is { } id ? $"/{id}" : "");

    /// <summary>The short link inside a QR code: counts the scan and opens the page.</summary>
    public static string ShortLink(string code) => $"/go/{code}";

    /// <summary>Absolute URL for canonical, og:url and sitemaps.</summary>
    public static string Absolute(string baseUrl, string path) => baseUrl.TrimEnd('/') + path;
}
