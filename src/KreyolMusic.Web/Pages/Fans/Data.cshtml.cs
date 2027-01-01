using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/account/data: downloads everything the site keeps about the signed-in fan, as a JSON file.</summary>
[Authorize]
public sealed class DataModel(IFanStore store, IEventGoingStore going, IPlaylistStore playlists, ISocialStore social,
    KreyolMusic.Core.Alerts.IAlertStore alerts, IContestStore contests, KreyolMusic.Core.Quiz.IQuizStore quiz,
    KreyolMusic.Core.Credits.ICreditStore credits, KreyolMusic.Core.Admin.IFanAccountStore accounts, IFanConnectionStore connections, TimeProvider time) : SitePageModel
{
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var member = User.MemberId() is { } id ? await store.GetMemberByIdAsync(id, ct) : null;
        if (member is null) return Redirect(SiteUrls.SignIn(Lang));
        var json = await store.ExportAsync(member.MemberId, ct);
        if (json is null) return NotFound();
        await store.AuditAsync(new AuditEntry("member.export", member.MemberId, member.Email, HttpContext.ClientIp(),
            HttpContext.UserAgent()), time.GetUtcNow(), ct);
        var doc = JsonNode.Parse(json)!.AsObject();
        doc["events_going"] = JsonSerializer.SerializeToNode((await going.MineAsync(member.MemberId, Lang, ct))
            .Select(e => new { event_id = e.EventId, title = e.Title, date = e.Start, reminder = e.Remind, since = e.Since }));
        doc["playlists"] = JsonNode.Parse(await playlists.ExportAsync(member.MemberId, ct));
        doc["community_polls"] = JsonNode.Parse(await social.ExportPollsAsync(member.MemberId, ct));
        doc["emails_and_cultures"] = JsonNode.Parse(await alerts.ExportAsync(member.MemberId, ct));
        doc["credits"] = JsonNode.Parse(await credits.ExportAsync(member.MemberId, ct));
        doc["contests"] = JsonNode.Parse(await contests.ExportAsync(member.MemberId, ct));
        doc["quiz"] = JsonNode.Parse(await quiz.ExportAsync(member.MemberId, ct));
        doc["warnings_and_pauses"] = JsonNode.Parse(await accounts.ExportAsync(member.MemberId, ct));
        doc["fan_page_and_connections"] = JsonNode.Parse(await connections.ExportAsync(member.MemberId, ct));
        var pretty = JsonSerializer.SerializeToUtf8Bytes(doc, new JsonSerializerOptions { WriteIndented = true });
        Response.Headers.CacheControl = "no-store";
        return File(pretty, "application/json; charset=utf-8", $"kreyolmusic-my-data-{time.GetUtcNow():yyyy-MM-dd}.json");
    }
}
