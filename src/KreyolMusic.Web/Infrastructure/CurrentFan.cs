using KreyolMusic.Core.Fans;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The signed-in fan's database row, loaded at most once per request. Permission checks
/// use this, not the token's claims, so a suspension or role change applies immediately.</summary>
public sealed class CurrentFan(IHttpContextAccessor http, IFanStore store)
{
    private Member? _member;
    private bool _loaded;

    public async Task<Member?> GetAsync(CancellationToken ct = default)
    {
        if (_loaded) return _member;
        _loaded = true;
        var user = http.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated == true && user.MemberId() is { } id)
            _member = await store.GetMemberByIdAsync(id, ct);
        return _member;
    }
}
