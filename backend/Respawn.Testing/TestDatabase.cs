using System.Collections.Concurrent;
using Npgsql;
using Respawn.Persistence;

namespace Respawn.Testing;

/// <summary>
/// The tests run against a real PostgreSQL, each test class in a database of its own: the classes run
/// side by side, the tests of one class one after the other, and each test empties its tables.
///
/// RESPAWN_TEST_DATABASE_URL names the server and a base name, `respawn_test` on the compose server by
/// default; a class's database takes the project's name and the class's in it
/// (`respawn_accounts_groups_test` for GroupsTests in Respawn.Accounts.Tests), beside the database the
/// compose app uses and never that one. It is created when missing. A base name that does not end in
/// `_test` is refused.
/// </summary>
internal static class TestDatabase
{
    private const string Suffix = "_test";

    /// <summary>The longest name PostgreSQL keeps (NAMEDATALEN - 1); the names here are ASCII.</summary>
    private const int MaxNameLength = 63;

    private static readonly string BaseUrl =
        Environment.GetEnvironmentVariable("RESPAWN_TEST_DATABASE_URL")
        ?? "postgresql://respawn:respawn@localhost:5432/respawn_test";

    private static readonly string ProjectPrefix = OwnPrefix();

    /// <summary>The class of the test under way, set before each test by <see cref="DatabasePerClassAttribute"/>.</summary>
    private static readonly AsyncLocal<string?> CurrentClass = new();

    private static readonly ConcurrentDictionary<string, Lazy<bool>> Created = new();

    /// <summary>The database of the test under way: its class's.</summary>
    public static string Url => UrlFor(ProjectPrefix + (CurrentClass.Value
        ?? throw new InvalidOperationException(
            "no test is under way: the database is its class's, and the test project needs [assembly: DatabasePerClass]")) + Suffix);

    /// <summary>The database of the test under way, as a connection string whose pool holds no more
    /// than this many connections: for a test of what the app does when connections are few.</summary>
    public static string UrlWithPoolOf(int connections)
    {
        var target = ConnectionStrings.Parse(Url);
        target.MaxPoolSize = connections;
        return target.ConnectionString;
    }

    public static string Name => ConnectionStrings.Parse(Url).Database!;

    public static void EnsureCreated()
    {
        var url = Url;
        _ = Created.GetOrAdd(url, _ => new Lazy<bool>(() =>
        {
            Create(url);
            return true;
        })).Value;
    }

    /// <summary>Points the helpers at the class's database for the test that starts: GroupsTests gives
    /// `groups`, so names stay short and readable.</summary>
    internal static void Enter(Type testClass)
    {
        var name = testClass.Name.EndsWith("Tests", StringComparison.Ordinal) ? testClass.Name[..^"Tests".Length] : testClass.Name;
        CurrentClass.Value = "_" + new string([.. name.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit)]);
    }

    internal static void Leave() => CurrentClass.Value = null;

    /// <summary>The same server, as a URI naming another database and, when given, another account.</summary>
    public static string UrlFor(string database, string? user = null, string? password = null)
    {
        var target = ConnectionStrings.Parse(BaseUrl);
        var credentials = $"{Uri.EscapeDataString(user ?? target.Username!)}:{Uri.EscapeDataString(password ?? target.Password!)}";
        return $"postgresql://{credentials}@{target.Host}:{target.Port}/{database}";
    }

    /// <summary>The base name with the test project's name in it, before the class's and the suffix:
    /// Respawn.Accounts.Tests gives respawn_accounts, and Respawn.Tests, the host's tests, respawn_host.</summary>
    private static string OwnPrefix()
    {
        var name = ConnectionStrings.Parse(BaseUrl).Database ?? "";
        if (!name.EndsWith(Suffix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"the tests empty their database: '{name}' is refused, its name must end in {Suffix}");
        }

        string[] projects =
        [
            .. AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetName().Name ?? "")
                .Where(assembly => assembly.StartsWith("Respawn.", StringComparison.Ordinal) && assembly.EndsWith(".Tests", StringComparison.Ordinal)),
        ];
        if (projects is not [var project])
        {
            throw new InvalidOperationException(
                "the test database is named after the one test project that runs, and these are loaded: "
                + $"{string.Join(", ", projects)}; a test project must not reference another");
        }

        var module = project == "Respawn.Tests"
            ? "host"
            : project["Respawn.".Length..^".Tests".Length].Replace('.', '_').ToLowerInvariant();
        return $"{name[..^Suffix.Length]}_{module}";
    }

    public static void Create(string url, string? owner = null)
    {
        var name = ConnectionStrings.Parse(url).Database;
        if (name is null || !name.EndsWith("_test", StringComparison.Ordinal) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
        {
            throw new InvalidOperationException($"the tests empty their database: '{name}' is refused, its name must end in _test");
        }

        // PostgreSQL cuts a longer name without a word: the database made would not be the one looked for.
        if (name.Length > MaxNameLength)
        {
            throw new InvalidOperationException(
                $"'{name}' is longer than the {MaxNameLength} characters PostgreSQL keeps: shorten the base name or the test class's");
        }

        using var admin = OpenAdmin();
        using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", admin);
        exists.Parameters.AddWithValue("name", name);
        if (exists.ExecuteScalar() is null)
        {
            Execute(admin, $"CREATE DATABASE \"{name}\"" + (owner is null ? "" : $" OWNER \"{owner}\""));
        }
    }

    /// <summary>Another database on the same server, as new: created when missing, its schemas dropped
    /// otherwise, `public` too, which is made again as PostgreSQL makes it. Never dropped
    /// itself: dropping a database makes the server write all it holds to disk first, which takes
    /// seconds while the classes' databases are being created side by side.</summary>
    public static string Fresh(string name, string? owner = null)
    {
        var url = UrlFor(name);
        Create(url, owner);
        using var connection = Open(url);
        var schemas = new List<string>();
        using (var listed = new NpgsqlCommand(
            "SELECT quote_ident(nspname) FROM pg_namespace "
            + "WHERE nspname NOT LIKE 'pg\\_%' AND nspname <> 'information_schema'",
            connection))
        using (var reader = listed.ExecuteReader())
        {
            while (reader.Read())
            {
                schemas.Add(reader.GetString(0));
            }
        }

        if (schemas.Count > 0)
        {
            Execute(connection, $"DROP SCHEMA {string.Join(", ", schemas)} CASCADE");
        }

        // `public` as a new database has it: the database's owner owns it, everyone may use it.
        Execute(connection, "CREATE SCHEMA IF NOT EXISTS public AUTHORIZATION pg_database_owner");
        Execute(connection, "GRANT USAGE ON SCHEMA public TO PUBLIC");

        return url;
    }

    /// <summary>Runs statements on the maintenance database: where databases and roles are created.</summary>
    public static void Admin(params string[] statements)
    {
        using var admin = OpenAdmin();
        foreach (var statement in statements)
        {
            Execute(admin, statement);
        }
    }

    /// <summary>Empties every table of the modules' schemas, whatever they are: a table a module adds is
    /// emptied without being named here. The migrations' history stays.</summary>
    public static void Truncate()
    {
        using var connection = Open(Url);
        var tables = new List<string>();
        using (var listed = new NpgsqlCommand(
            "SELECT format('%I.%I', schemaname, tablename) FROM pg_tables "
            + "WHERE schemaname NOT IN ('pg_catalog', 'information_schema', 'public') AND tablename <> '__EFMigrationsHistory'",
            connection))
        using (var reader = listed.ExecuteReader())
        {
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        if (tables.Count > 0)
        {
            Execute(connection, $"TRUNCATE {string.Join(", ", tables)} CASCADE");
        }
    }

    /// <summary>Lets anyone register, as an administrator would: a test that needs a second account
    /// says so here, and no other test project names the table that is kept in.</summary>
    public static void OpenRegistration() =>
        Run("INSERT INTO accounts.settings (key, value) VALUES ('registration_open', 'true') ON CONFLICT DO NOTHING");

    /// <summary>Runs a statement on the tests' database: what an administrator's route will do later.</summary>
    public static void Run(string statement)
    {
        using var connection = Open(Url);
        Execute(connection, statement);
    }

    public static NpgsqlConnection Open(string url)
    {
        var target = ConnectionStrings.Parse(url);
        target.Pooling = false; // nothing of a test stays connected after it
        var connection = new NpgsqlConnection(target.ConnectionString);
        connection.Open();
        return connection;
    }

    /// <summary>A data source on one of the tests' databases, for a test that migrates it itself.</summary>
    public static NpgsqlDataSource DataSource(string url) => NpgsqlDataSource.Create(ConnectionStrings.Parse(url).ConnectionString);

    private static NpgsqlConnection OpenAdmin() => Open(UrlFor("postgres"));

#pragma warning disable CA2100 // the statements are the tests' own, with names checked above
    private static void Execute(NpgsqlConnection connection, string statement)
    {
        using var command = new NpgsqlCommand(statement, connection);
        command.ExecuteNonQuery();
    }
#pragma warning restore CA2100
}
