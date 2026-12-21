using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;

namespace KreyolMusic.Core.Data;

/// <summary>The only way the app talks to the database: by calling a named database function
/// (database/public/001_public_functions.sql, database/fans/003_functions.sql). There is no inline SQL;
/// this builds the call "select * from schema.fn_public_x(p_a => @p_a, …)" from a checked name and
/// parameters, so values are always sent as parameters.</summary>
public static partial class DbFunction
{
    /// <summary>The naming rule for every function the site calls.</summary>
    public const string Prefix = "fn_public_";

    public static NpgsqlCommand Call(NpgsqlDataSource db, string function, params NpgsqlParameter[] args)
    {
        if (!Name().IsMatch(function))
            throw new ArgumentException($"'{function}' is not a {Prefix} function in the public or fans schema.", nameof(function));
        var named = string.Join(", ", args.Select(a =>
        {
            if (!ParamName().IsMatch(a.ParameterName))
                throw new ArgumentException($"Bad parameter name '{a.ParameterName}'.", nameof(args));
            return $"{a.ParameterName} => @{a.ParameterName}";
        }));
        var cmd = db.CreateCommand($"select * from {function}({named})");
        cmd.Parameters.AddRange(args);
        return cmd;
    }

    /// <summary>A parameter; null is sent as SQL null.</summary>
    public static NpgsqlParameter P(string name, object? value) => new(name, value ?? DBNull.Value);

    /// <summary>A typed parameter, for values that may be null (the type tells Postgres which overload).</summary>
    public static NpgsqlParameter P(string name, NpgsqlDbType type, object? value) =>
        new(name, type) { Value = value ?? DBNull.Value };

    [GeneratedRegex("^(public|fans)\\.fn_public_[a-z0-9_]+$")]
    private static partial Regex Name();

    [GeneratedRegex("^p_[a-z0-9_]+$")]
    private static partial Regex ParamName();
}
