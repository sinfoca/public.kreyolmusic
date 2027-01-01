using KreyolMusic.Core.Data;
using Npgsql;

namespace KreyolMusic.Tests.Unit;

public class DatabasePoolTests
{
    [Theory]
    [InlineData("Host=db;Username=web", DatabasePool.MaxConnections)]
    [InlineData("Host=db;Username=web;Maximum Pool Size=14", 14)]
    public void The_site_stays_within_the_poolers_limit_unless_told_otherwise(string given, int expected)
    {
        var limited = new NpgsqlConnectionStringBuilder(DatabasePool.Limit(given));
        Assert.Equal(expected, limited.MaxPoolSize);
        Assert.Equal(("db", "web"), (limited.Host, limited.Username));
    }
}
