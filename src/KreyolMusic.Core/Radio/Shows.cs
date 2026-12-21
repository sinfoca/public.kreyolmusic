using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Radio;

/// <summary>A radio show on the station (tshow with show_type 'Radio Show').</summary>
public sealed record RadioShow(int ShowId, int SiteId, string Title, string? Description, string? CoverPath,
    string? HostName, string? Language)
{
    public string Slug => KreyolMusic.Core.Routing.Slug.From(Title, "show");
}

public interface IRadioShowRepository
{
    Task<IReadOnlyList<RadioShow>> GetRadioShowsAsync(CancellationToken ct = default);
}

public sealed class NpgsqlRadioShowRepository(NpgsqlDataSource db) : IRadioShowRepository
{
    public async Task<IReadOnlyList<RadioShow>> GetRadioShowsAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "public.fn_public_radio_show_list");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<RadioShow>();
        while (await r.ReadAsync(ct))
            list.Add(new RadioShow(r.GetInt32(0), r.GetInt32(1), r.GetString(2), Str(r, 3), Str(r, 4), Str(r, 5), Str(r, 6)));
        return list;
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
