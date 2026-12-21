using Npgsql;

namespace KreyolMusic.Tests.Integration;

/// <summary>Signs up fans for tests, the way a person would, and promotes moderators.</summary>
internal static class Fans
{
    public static async Task<HttpClient> SignUpAsync(KreyolWebFactory factory, string email, string name)
    {
        var client = factory.Browser();
        var r = await client.SubmitFormAsync("/en/sign-in", new() { ["Email"] = email });
        Assert.Equal("/en/sign-in/verify", r.Location());
        r = await client.SubmitFormAsync("/en/sign-in/verify", new() { ["Code"] = factory.Email.LastCodeFor(email) });
        Assert.Equal("/en/join", r.Location());
        r = await client.SubmitFormAsync("/en/join", new()
        {
            ["DisplayName"] = name, ["PreferredLang"] = "en", ["SiteId"] = "", ["AcceptTerms"] = "true",
        });
        Assert.Equal("/en/account", r.Location());
        return client;
    }

    public static async Task SetRoleAsync(string email, string role) =>
        await ExecAsync("update fans.member set role = @r where email = @e", ("r", role), ("e", email));

    public static async Task<object?> ScalarAsync(string sql, params (string, object)[] args)
    {
        await using var conn = new NpgsqlConnection(KreyolWebFactory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
        return await cmd.ExecuteScalarAsync();
    }

    public static Task ExecAsync(string sql, params (string, object)[] args) => ScalarAsync(sql, args);
}
