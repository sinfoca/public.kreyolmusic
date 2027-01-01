using Npgsql;

namespace KreyolMusic.Core.Data;

/// <summary>Keeps the site within the connections that the database's pooler accepts. Supabase's session pooler takes 15 for
/// the site's role and refuses the next one at once, which gave visitors an error page. Within its own limit,
/// the site waits a moment for a free connection instead.</summary>
public static class DatabasePool
{
    /// <summary>Two copies of the site run at once during a deploy, and both have to fit in the pooler's 15.</summary>
    public const int MaxConnections = 7;

    /// <summary>The connection string with the limit, unless it sets a "Maximum Pool Size" of its own.</summary>
    public static string Limit(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.MaxPoolSize == new NpgsqlConnectionStringBuilder().MaxPoolSize) builder.MaxPoolSize = MaxConnections;
        return builder.ConnectionString;
    }
}
