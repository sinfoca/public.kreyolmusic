using System.Net;
using KreyolMusic.Core.Data;
using Microsoft.AspNetCore.Hosting;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

/// <summary>Production's pooler refuses the 16th connection. A role with the same limit stands in for it.</summary>
public sealed class BusyDatabaseTests : IAsyncLifetime
{
    private const string Role = "kreyol_busy_test";
    private readonly KreyolWebFactory _factory = new();

    public async Task InitializeAsync()
    {
        if (KreyolWebFactory.ConnectionString is null) return;
        await KreyolWebFactory.ResetDatabaseAsync();
        await RunAsync($"drop role if exists {Role}; create role {Role} login password 'test' connection limit 15 in role current_user");
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        if (KreyolWebFactory.ConnectionString is null) return;
        NpgsqlConnection.ClearAllPools();
        await RunAsync($"select pg_terminate_backend(pid) from pg_stat_activity where usename = '{Role}'; drop role if exists {Role}");
    }

    [DbFact]
    public async Task Many_visitors_at_once_all_get_their_page()
    {
        var limited = new NpgsqlConnectionStringBuilder(KreyolWebFactory.ConnectionString) { Username = Role, Password = "test" };
        await using var site = _factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Kreyol", limited.ConnectionString));
        using var browser = site.CreateClient();
        string[] pages = ["", "/news", "/events", "/music", "/community", "/search?q=ma", "/about", "/store"];
        var answers = await Task.WhenAll(new[] { "en", "fr", "ht", "es", "pt", "zh", "ja" }
            .SelectMany(lang => pages.Select(async page => (Url: $"/{lang}{page}", (await browser.GetAsync($"/{lang}{page}")).StatusCode))));
        Assert.Empty(answers.Where(a => a.StatusCode != HttpStatusCode.OK));
        Assert.True(DatabasePool.MaxConnections * 2 <= 15, "The old and the new version have to fit together during a deploy.");
    }

    private static async Task RunAsync(string sql)
    {
        await using var db = NpgsqlDataSource.Create(KreyolWebFactory.ConnectionString!);
        await using var cmd = db.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }
}
