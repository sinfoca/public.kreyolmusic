using System.Net;
using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>"https://host" that links in emails open. An email has no visitor to take the address from, so it is the
/// Email:SiteUrl setting, else this app's own Azure address (kreyolmusic.com still shows the old site), else Storage:SiteBaseUrl.</summary>
public sealed class EmailLinks(IConfiguration config, StorageOptions storage)
{
    public string BaseUrl { get; } = (config["Email:SiteUrl"] is { Length: > 0 } set ? set
        : config["WEBSITE_HOSTNAME"] is { Length: > 0 } host ? $"https://{host}"
        : storage.SiteBaseUrl).TrimEnd('/');
}

/// <summary>Finds what is new, then emails the fans who asked: replies and alerts once a day at most each, the weekly email from Friday.
/// Nothing is sent until an owner switches emails on at /admin/emails.</summary>
public sealed class FanEmails(IAlertStore store, IEventRepository events, IContentRepository content, ISocialStore social,
    ITranslationStore translations, SiteRegistry sites, IEmailSender email, EmailLinks links, StorageOptions storage, TimeProvider time, ILogger<FanEmails> log,
    KreyolMusic.Core.Credits.ICreditStore credits, KreyolMusic.Core.Market.IStoreRepository stores,
    KreyolMusic.Core.Market.ITrustStore trust, IFanConnectionStore connections, KreyolMusic.Core.Fans.IFanStore fans)
{
    private const int MaxFailures = 5;
    private const int AlertItems = 5;
    /// <summary>The most replies shown per thread.</summary>
    private const int ReplyItems = 5;

    /// <summary>The email service allows a few messages a second, and sign-in codes share that limit.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

    public sealed record Line(string Title, string? Detail, string Url, string? Image);
    public sealed record Section(string Heading, IReadOnlyList<Line> Lines, int More = 0);

    /// <summary>One round: returns how many emails went out.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        await store.ScanAsync(time.GetUtcNow(), ct);
        var settings = await store.GetSettingsAsync(time.GetUtcNow(), ct);
        if (!settings.IsOpen) return 0;
        var sent = 0;
        var failed = new List<DueEmail>();
        string? error = null;
        try
        {
            foreach (var list in new[] { EmailList.Replies, EmailList.Weekly, EmailList.Alerts })
            {
                while (failed.Count < MaxFailures && await store.ClaimAsync(list, time.GetUtcNow(), ct) is { } due)
                {
                    var sending = false;
                    try
                    {
                        if (await BuildAsync(due, settings.MailingAddress!, ct) is not { } message) continue; // nothing new
                        if (sent + failed.Count > 0) await Task.Delay(Pause, ct);
                        sending = true;
                        await email.SendAsync(message, ct);
                        sent++;
                        await store.CountSentAsync(list, time.GetUtcNow(), CancellationToken.None);
                    }
                    catch (Exception e)
                    {
                        // After a timeout the email may have gone out: better one missed than the same one twice.
                        if (!sending || WasNotSent(e)) failed.Add(due);
                        if (ct.IsCancellationRequested) throw;
                        error = e.Message;
                        log.LogWarning(e, "The {List} email could not be sent", list);
                        if (!failed.Contains(due)) break;
                    }
                }
            }
        }
        finally
        {
            foreach (var f in failed) await store.ReleaseAsync(f, CancellationToken.None);
            if (error is not null) await store.NoteErrorAsync(error, time.GetUtcNow(), CancellationToken.None);
            else if (sent > 0 && settings.LastError is not null) await store.NoteErrorAsync(null, time.GetUtcNow(), CancellationToken.None);
        }
        return sent;
    }

    private static bool WasNotSent(Exception e) => e is InvalidOperationException // the email service refused it
        or HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError };

    /// <summary>The email a due fan should get, or null when there is nothing to tell them.</summary>
    public async Task<EmailMessage?> BuildAsync(DueEmail due, string mailingAddress, CancellationToken ct = default) =>
        due.List == EmailList.Weekly ? await WeeklyAsync(due, mailingAddress, ct)
            : due.List == EmailList.Replies ? await RepliesAsync(due, mailingAddress, ct)
            : Alert(due, await store.ListNewAsync(Fan(due), due.Lang, due.Since, time.GetUtcNow(), AlertItems, true, ct), mailingAddress);

    /// <summary>A sample for an owner: written as if for a fan who follows everything. Its unsubscribe link does nothing.</summary>
    public Task<EmailMessage?> SampleAsync(string list, string to, string mailingAddress, CancellationToken ct = default) =>
        BuildAsync(new DueEmail(list, Guid.Empty, to, "en", Guid.Empty, time.GetUtcNow().AddDays(-7), null), mailingAddress, ct);

    /// <summary>Who replied to the fan, thread by thread, with what else is new in one line at the end.</summary>
    private async Task<EmailMessage?> RepliesAsync(DueEmail due, string mailingAddress, CancellationToken ct)
    {
        var lang = due.Lang;
        var lines = Fan(due) is { } fan ? await connections.NotificationsAsync(fan, 50, due.Since, ct) : Samples(time.GetUtcNow());
        var replies = lines.Where(n => NotificationKind.IsReply(n.Kind)).ToList();
        if (replies.Count == 0) return null;
        var name = Fan(due) is { } id ? (await fans.GetMemberByIdAsync(id, ct))?.DisplayName : "Nadège";
        static string H(string s) => WebUtility.HtmlEncode(s);
        var intro = UiText.Format(lang, "emails.repliesIntro", name ?? "");
        var answer = UiText.Get(lang, "emails.repliesAnswer");
        var text = new System.Text.StringBuilder(intro).Append("\n\n");
        var html = new System.Text.StringBuilder();
        foreach (var g in replies.GroupBy(n => (n.TargetType, n.TargetId)))
        {
            var url = Url(FanText.Target(lang, g.Last()));
            text.Append((g.First().Title ?? "").ToUpperInvariant()).Append('\n');
            html.Append($"""<h2 style="font-size:18px;line-height:1.35;color:#101a59;margin:26px 0 12px">{H(g.First().Title ?? "")}</h2><table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="border-collapse:collapse">""");
            foreach (var n in g.Reverse().Take(ReplyItems))
            {
                var quote = FanText.Short(n.Quote ?? "", 300);
                text.Append("- ").Append(n.ActorName).Append(": ").Append(quote).Append('\n');
                html.Append($"""<tr><td width="52" valign="top" style="padding:12px 0;border-top:1px solid #dfe2ec"><div style="width:40px;height:40px;border-radius:50%;background:#101a59;color:#ffffff;font-size:17px;font-weight:bold;line-height:40px;text-align:center">{H(Artists.Initials(n.ActorName))}</div></td><td valign="top" style="padding:12px 0;border-top:1px solid #dfe2ec;font-size:16px;line-height:1.5"><strong>{H(n.ActorName)}</strong><br>{H(quote)}</td></tr>""");
            }
            html.Append("</table>");
            if (g.Count() > ReplyItems)
            {
                var more = UiText.Format(lang, "emails.more", g.Count() - ReplyItems);
                text.Append(more).Append('\n');
                html.Append($"""<p style="margin:6px 0;font-size:14px">{H(more)}</p>""");
            }
            text.Append(answer).Append(": ").Append(url).Append("\n\n");
            html.Append($"""<p style="margin:16px 0 0"><a href="{H(url)}" style="display:inline-block;background:#101a59;color:#ffffff;text-decoration:none;font-weight:bold;border-radius:8px;padding:13px 24px">{H(answer)}</a></p>""");
        }
        var also = lines.Where(n => !NotificationKind.IsReply(n.Kind) && n.Kind != NotificationKind.Trusted).Take(5).Select(n => FanText.Plain(lang, n)).ToList();
        if (also.Count > 0)
        {
            var line = UiText.Get(lang, "emails.repliesAlso") + " " + string.Join(" · ", also);
            text.Append(line).Append("\n\n");
            html.Append($"""<p style="margin:24px 0 0;font-size:15px;line-height:1.5">{H(line)}</p>""");
        }
        var latest = replies[0];
        return Wrap(due, UiText.Format(lang, "emails.repliesSubject." + latest.Kind, latest.ActorName),
            $"""<h1 style="margin:0;font-size:24px;line-height:1.3;color:#101a59">{H(intro)}</h1>{html}""", text, mailingAddress);
    }

    /// <summary>What the sample for an owner shows.</summary>
    private static IReadOnlyList<Notification> Samples(DateTimeOffset now)
    {
        Notification Line(string kind, string name, string? quote, int others = 0) => new(0, kind, Guid.Empty, name, others,
            kind == NotificationKind.Follow ? null : TargetType.Thread, kind == NotificationKind.Follow ? null : 0,
            "Which konpa album got you into the genre?", quote, null, now, false, false);
        return
        [
            Line(NotificationKind.Reply, "Marie-Claire", "The one my uncle played every Christmas. We knew every word before we could read."),
            Line(NotificationKind.Reply, "Kenny", "Same here, but at my aunt’s wedding!"),
            Line(NotificationKind.Reaction, "Ti Jo", null, 2), Line(NotificationKind.Follow, "Wilner", null),
        ];
    }

    private static Guid? Fan(DueEmail due) => due.MemberId == Guid.Empty ? null : due.MemberId;

    private EmailMessage? Alert(DueEmail due, IReadOnlyList<NewItem> items, string mailingAddress)
    {
        if (items.Count == 0) return null;
        var lang = due.Lang;
        var first = items[0];
        var others = items.GroupBy(i => i.Kind).Sum(g => g.First().Total) - 1;
        var from = first.Via ?? "Kreyol Music";
        var title = first is { Kind: NewKind.Song, SongCount: 1, SongTitle: { } song } ? song : first.Title;
        var subject = others == 0 ? UiText.Format(lang, "emails.alertOne", from, title) : UiText.Format(lang, "emails.alertMany", from, title, others);
        return Compose(due, subject, UiText.Get(lang, "emails.alertIntro"), FollowSections(items, lang), mailingAddress);
    }

    private async Task<EmailMessage?> WeeklyAsync(DueEmail due, string mailingAddress, CancellationToken ct)
    {
        var lang = due.Lang;
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var sections = new List<Section>();
        if (await social.GetWeeklyQuestionAsync(ct) is { IsActive: true } pinned)
        {
            var q = (await translations.InLanguageAsync([pinned], lang, ct))[0];
            sections.Add(new(UiText.Get(lang, "question.title"),
                [new(q.ShownTitle, null, Url(SiteUrls.Thread(lang, q.ThreadId, Slug.From(q.Title, "thread"))), null)]));
        }

        var mine = Fan(due) is { } fan ? await store.ListNewAsync(fan, lang, due.Since, now, 3, false, ct) : [];
        if (mine.Count > 0)
            sections.Add(new(UiText.Get(lang, "emails.fromFollows"), mine.Select(i => ToLine(i, lang)).ToList()));
        var shown = mine.Select(i => (i.Kind, i.ItemId)).ToHashSet();

        var songs = (await store.ListNewAsync(null, lang, due.Since, now, 6, false, ct))
            .Where(i => i.Kind == NewKind.Song && !shown.Contains((i.Kind, i.ItemId))).Take(3).Select(i => ToLine(i, lang)).ToList();
        if (songs.Count > 0) sections.Add(new(UiText.Get(lang, "emails.songs"), songs));

        // Two per culture at most: some weeks one culture gets dozens of articles at once.
        var names = (await sites.AllAsync(ct)).ToDictionary(s => s.SiteId, s => s.Name.Trim());
        var stories = (await content.GetLatestArticlesAsync(SiteUrls.GlobalSiteId, lang, 200, ct))
            .Where(a => a.PublishedAt > due.Since && !shown.Contains((NewKind.News, a.NewsId)))
            .GroupBy(a => a.SiteId).SelectMany(g => g.Take(2)).OrderByDescending(a => a.PublishedAt).Take(5)
            .Select(a => new Line(a.Title, names.GetValueOrDefault(a.SiteId), Url(SiteUrls.Article(lang, a.NewsId, a.Slug)), Image(a.HeroImagePath)))
            .ToList();
        if (stories.Count > 0) sections.Add(new(UiText.Get(lang, "emails.stories"), stories));

        var upcoming = EventCalendar.Group(await events.GetEventsAsync(SiteUrls.GlobalSiteId, lang, ct: ct), today).Upcoming
            .Where(e => e.StartsOn <= today.AddDays(14) && !shown.Contains((NewKind.Event, e.EventId))).Take(5)
            .Select(e => new Line(e.Title, EventDates.Format(e.StartsOn, e.EndsOn, lang), Url(SiteUrls.Event(lang, e.EventId, e.Slug)), Image(e.ImagePath)))
            .ToList();
        if (upcoming.Count > 0) sections.Add(new(UiText.Get(lang, "emails.comingUp"), upcoming));

        // Businesses that paid for a mention, always marked as sponsored.
        var sponsors = new List<Line>();
        foreach (var id in await credits.PromotedAsync(KreyolMusic.Core.Credits.CreditService.Newsletter, now, ct))
            if (await stores.GetAsync(id, now, ct) is { IsListed: true } s && !(await trust.DetailAsync(id, now, ct)).HasNotice)
                sponsors.Add(new(s.Name, s.Tagline, Url(SiteUrls.Store(lang, s.StoreId, Slug.From(s.Name, "store"))), null));
        if (sponsors.Count > 0) sections.Add(new(UiText.Get(lang, "credits.sponsored"), sponsors));

        // The question alone stays pinned for weeks: not worth an email.
        return mine.Count + songs.Count + stories.Count + upcoming.Count == 0 ? null
            : Compose(due, UiText.Get(lang, "emails.weeklySubject"), UiText.Get(lang, "emails.weeklyIntro"), sections, mailingAddress);
    }

    private List<Section> FollowSections(IReadOnlyList<NewItem> items, string lang) =>
        items.GroupBy(i => i.Kind).Select(g => new Section(UiText.Get(lang, g.Key switch
        {
            NewKind.Song => "emails.songs", NewKind.Event => "emails.events", _ => "emails.stories",
        }), g.Select(i => ToLine(i, lang)).ToList(), g.First().Total - g.Count())).ToList();

    private Line ToLine(NewItem i, string lang) => new(i.ShownTitle(), i.Detail(lang), Url(i.Path(lang)), Image(i.ImagePath));

    private string Url(string path) => links.BaseUrl + path;
    private string? Image(string? path) => MediaUrls.ResolveFromStorage(storage, path);

    private EmailMessage Compose(DueEmail due, string subject, string intro, IReadOnlyList<Section> sections, string mailingAddress)
    {
        var lang = due.Lang;
        static string H(string s) => WebUtility.HtmlEncode(s);
        var account = Url(SiteUrls.Account(lang) + "#new");
        var text = new System.Text.StringBuilder(intro).Append("\n\n");
        var html = new System.Text.StringBuilder();
        foreach (var s in sections)
        {
            text.Append(s.Heading.ToUpperInvariant()).Append('\n');
            html.Append($"""<h2 style="font-size:18px;color:#101a59;margin:28px 0 8px">{H(s.Heading)}</h2><table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="border-collapse:collapse">""");
            foreach (var l in s.Lines)
            {
                text.Append("- ").Append(l.Title).Append(l.Detail is null ? "" : $" ({l.Detail})").Append("\n  ").Append(l.Url).Append('\n');
                var image = l.Image is null ? "" : $"""<td width="84" valign="top" style="padding:10px 14px 10px 0"><a href="{H(l.Url)}"><img src="{H(l.Image)}" alt="" width="84" height="84" style="display:block;width:84px;height:84px;object-fit:cover;border-radius:8px;border:0"></a></td>""";
                var detail = l.Detail is null ? "" : $"""<br><span style="font-size:14px;color:#5b6278">{H(l.Detail)}</span>""";
                html.Append($"""<tr>{image}<td valign="middle" {(l.Image is null ? "colspan=\"2\" " : "")}style="padding:10px 0;font-size:16px;line-height:1.4"><a href="{H(l.Url)}" style="color:#101a59;font-weight:bold;text-decoration:none">{H(l.Title)}</a>{detail}</td></tr>""");
            }
            html.Append("</table>");
            if (s.More > 0)
            {
                var more = UiText.Format(lang, "emails.more", s.More);
                text.Append(more).Append(": ").Append(account).Append('\n');
                html.Append($"""<p style="margin:6px 0;font-size:14px"><a href="{H(account)}" style="color:#d80100">{H(more)}</a></p>""");
            }
            text.Append('\n');
        }
        return Wrap(due, subject, $"""<p style="font-size:16px;line-height:1.5;margin:0">{H(intro)}</p>{html}""", text, mailingAddress);
    }

    /// <summary>Puts the site's name above the content, and below it why the fan gets this email, how to stop it, and our address.</summary>
    private EmailMessage Wrap(DueEmail due, string subject, string content, System.Text.StringBuilder text, string mailingAddress)
    {
        var lang = due.Lang;
        string T(string key) => UiText.Get(lang, key);
        static string H(string s) => WebUtility.HtmlEncode(s);
        var stop = Url(SiteUrls.EmailStop(lang, due.Key, due.List));
        var manage = Url(SiteUrls.AccountEmails(lang));
        var why = T(due.List switch { EmailList.Weekly => "emails.whyWeekly", EmailList.Replies => "emails.whyReplies", _ => "emails.whyAlerts" });
        var address = string.Join(", ", mailingAddress.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        // A title can't add a line to the subject.
        subject = string.Join(' ', subject.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        text.Append($"--\n{why}\n{T("emails.stop")}: {stop}\n{T("emails.manage")}: {manage}\nKreyol Music, {address}");
        var body = $"""
            <!DOCTYPE html>
            <html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{H(subject)}</title></head>
            <body style="margin:0;padding:0;background:#f7f8fc">
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:560px;margin:0 auto;padding:24px 20px;background:#ffffff;color:#101426">
              <p style="font-size:20px;font-weight:bold;color:#101a59;margin:0 0 12px"><a href="{H(Url(SiteUrls.Home(lang)))}" style="color:#101a59;text-decoration:none">Kreyol Music</a></p>
              {content}
              <div style="margin-top:32px;padding-top:16px;border-top:1px solid #dfe2ee;font-size:13px;line-height:1.6;color:#5b6278">
                <p style="margin:0 0 8px">{H(why)}</p>
                <p style="margin:0 0 8px"><a href="{H(stop)}" style="color:#101a59">{H(T("emails.stop"))}</a> · <a href="{H(manage)}" style="color:#101a59">{H(T("emails.manage"))}</a></p>
                <p style="margin:0">Kreyol Music, {H(address)}</p>
              </div>
            </div>
            </body></html>
            """;
        return new EmailMessage(due.Email, subject, body, text.ToString()) { UnsubscribeUrl = stop };
    }
}

public static class NewItemText
{
    /// <summary>The song's name when there is one new song, else the release's.</summary>
    public static string ShownTitle(this NewItem i) => i is { Kind: NewKind.Song, SongCount: 1, SongTitle: { } song } ? song : i.Title;

    /// <summary>A song, an event and a story in turn, so many new songs at once don't hide the rest.</summary>
    public static List<NewItem> InTurn(this IEnumerable<NewItem> items) =>
        items.GroupBy(i => i.Kind).SelectMany(g => g.Select((item, n) => (Item: item, n))).OrderBy(x => x.n).Select(x => x.Item).ToList();

    /// <summary>"Dug G · 3 songs", "28 Dec 2026 · Haiti" or "Haiti".</summary>
    public static string? Detail(this NewItem i, string lang)
    {
        var parts = new List<string>();
        if (i.Artists is not null) parts.Add(i.Artists);
        if (i.SongCount > 1) parts.Add(UiText.Format(lang, "emails.songCount", i.SongCount));
        if (i.Start is { } start) parts.Add(EventDates.Format(start, i.End, lang));
        if (i.Via is not null && !(i.Artists?.Contains(i.Via, StringComparison.OrdinalIgnoreCase) ?? false)) parts.Add(i.Via);
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }
}

/// <summary>Runs FanEmails two minutes after the site starts, then every 15 minutes.</summary>
public sealed class FanEmailWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<FanEmailWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), time, stoppingToken);
            while (true)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var sent = await scope.ServiceProvider.GetRequiredService<FanEmails>().RunAsync(stoppingToken);
                    if (sent > 0) log.LogInformation("Sent {Count} fan emails", sent);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogError(e, "Fan emails failed; trying again in 15 minutes");
                }
                await Task.Delay(TimeSpan.FromMinutes(15), time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
