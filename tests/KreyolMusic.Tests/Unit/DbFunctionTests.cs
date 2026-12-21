using System.Text.RegularExpressions;
using KreyolMusic.Core.Data;
using Npgsql;

namespace KreyolMusic.Tests.Unit;

/// <summary>The app may only call fn_public_ database functions: no inline SQL anywhere in src.</summary>
public partial class DbFunctionTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KreyolMusic.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static IEnumerable<(string Path, string Text)> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".cshtml"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => (f, File.ReadAllText(f)));

    [Fact]
    public void Only_DbFunction_builds_commands()
    {
        var offenders = SourceFiles()
            .Where(f => Path.GetFileName(f.Path) != "DbFunction.cs")
            .Where(f => f.Text.Contains("CreateCommand(") || f.Text.Contains("new NpgsqlCommand(")
                        || f.Text.Contains("NpgsqlBatch") || f.Text.Contains("ExecuteSqlRaw"))
            .Select(f => f.Path)
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void No_inline_sql_in_source()
    {
        // DbFunction.cs is the one place that writes the "select * from fn_public_…(…)" call.
        var offenders = SourceFiles()
            .Where(f => Path.GetFileName(f.Path) != "DbFunction.cs")
            .SelectMany(f => InlineSql().Matches(f.Text).Select(m => $"{f.Path}: {m.Value}"))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_called_function_exists_in_the_sql_files()
    {
        var root = RepoRoot();
        var defined = Directory.EnumerateFiles(Path.Combine(root, "database"), "*.sql", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".down.sql"))
            .SelectMany(f => Defined().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet();
        var called = SourceFiles().SelectMany(f => Called().Matches(f.Text).Select(m => m.Groups[1].Value)).ToHashSet();

        Assert.NotEmpty(called);
        Assert.Empty(called.Except(defined));
        Assert.All(defined, name => Assert.Contains(".fn_public_", name));
    }

    [Theory]
    [InlineData("public.fn_public_site_list")]
    [InlineData("fans.fn_public_fan_member_item")]
    public void Accepts_fn_public_functions(string name)
    {
        using var db = NpgsqlDataSource.Create("Host=localhost");
        using var cmd = DbFunction.Call(db, name, DbFunction.P("p_id", 1), DbFunction.P("p_lang", "en"));
        Assert.Equal($"select * from {name}(p_id => @p_id, p_lang => @p_lang)", cmd.CommandText);
        Assert.Equal(2, cmd.Parameters.Count);
    }

    [Theory]
    [InlineData("public.tnews")]
    [InlineData("fn_public_site_list")]
    [InlineData("public.fn_site_list")]
    [InlineData("auth.fn_public_x")]
    [InlineData("public.fn_public_x(); drop table public.tnews; --")]
    [InlineData("PUBLIC.FN_PUBLIC_X")]
    public void Rejects_anything_else(string name)
    {
        using var db = NpgsqlDataSource.Create("Host=localhost");
        Assert.Throws<ArgumentException>(() => DbFunction.Call(db, name));
    }

    [Fact]
    public void Rejects_bad_parameter_names()
    {
        using var db = NpgsqlDataSource.Create("Host=localhost");
        Assert.Throws<ArgumentException>(() => DbFunction.Call(db, "public.fn_public_site_list", DbFunction.P("id) or (1=1", 1)));
    }

    // A string literal that starts like a SQL statement.
    [GeneratedRegex("\"\"?\"?\\s*(select|insert|update|delete|with|merge|create|drop|alter|truncate)\\s", RegexOptions.IgnoreCase)]
    private static partial Regex InlineSql();

    [GeneratedRegex("create or replace function ((?:public|fans)\\.fn_public_[a-z0-9_]+)\\(")]
    private static partial Regex Defined();

    [GeneratedRegex("\"((?:public|fans)\\.fn_public_[a-z0-9_]+)\"")]
    private static partial Regex Called();
}
