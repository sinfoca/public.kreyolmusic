using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

/// <summary>IArticleViews over fans.fn_public_article_view_add (database/fans/015_admin_dashboard.sql).</summary>
public sealed class NpgsqlArticleViews(NpgsqlDataSource db) : IArticleViews
{
    public async Task AddAsync(long newsId, DateOnly day, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_article_view_add", P("p_news_id", newsId), P("p_day", day));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
