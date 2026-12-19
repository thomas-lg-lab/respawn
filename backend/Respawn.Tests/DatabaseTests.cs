using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Data.Common;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Persistence;
using Respawn.SharedKernel;
using Respawn.Testing;

namespace Respawn.Tests;

/// <summary>The database layer when things go wrong: unreachable, a failed migration, a changed
/// connection string.</summary>
public sealed class DatabaseTests
{
    private const string Role = "respawn_rotation_test";

    /// <summary>The database's own lines at debug level too: a trouble said again is said there.</summary>
    private const string DebugLog = "Logging:LogLevel:Respawn.Persistence";

    [Fact]
    public async Task An_unreachable_database_is_given_up_quickly()
    {
        // An address of the documentation range: nothing answers there. The app's clock stands still, so
        // that the pause before the next attempt lasts as long as the test needs.
        var clock = new TestClock();
        await using var app = TestApp.Create(
            new()
            {
                ["RESPAWN_DATABASE_URL"] = "postgresql://respawn:not-in-the-log@192.0.2.1:5432/respawn_test?connect_timeout=1",
                [DebugLog] = "Debug",
            },
            services => services.AddSingleton<TimeProvider>(clock));
        // The first attempt is started with the app, in the background.
        var watch = Stopwatch.StartNew();
        using var client = app.Browser();
        // A request while it connects is not told the database is busy: nothing says it will answer.
        var connecting = await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "database_unavailable"), await connecting.RefusalAsync());
        Assert.Null(connecting.Headers.RetryAfter);
        await app.Logs.WaitForAsync("database unreachable");
        // The connection string's timeout of one second, not Npgsql's default of fifteen nor what the
        // network stack would wait: a bound far from both, which a slow machine does not reach.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"the attempt took {watch.Elapsed}");

        // Until the next attempt is due, requests are answered at once, as down rather than busy (no
        // Retry-After: nothing is under way), and no connection is attempted: each attempt says so in the log.
        var down = await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "database_unavailable"), await down.RefusalAsync());
        Assert.Null(down.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await client.GetAsync("/readyz", TestContext.Current.CancellationToken).StatusAsync());
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(1, app.Logs.Count("database unreachable"));
        Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/healthz", TestContext.Current.CancellationToken).StatusAsync());

        // Once it is due, the next request or readiness check starts another attempt. It fails as the
        // first did: that is said at debug level only, so a probe asking every few seconds does not fill
        // the log.
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await client.GetAsync("/readyz", TestContext.Current.CancellationToken).StatusAsync());
        await app.Logs.WaitForAsync("database still unreachable");
        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await client.GetAsync("/readyz", TestContext.Current.CancellationToken).StatusAsync());
        await app.Logs.WaitForAsync("database still unreachable", 2);
        Assert.Equal(1, app.Logs.Count("Warning database unreachable"));
        Assert.DoesNotContain("not-in-the-log", app.Logs.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_connection_string_is_read_in_both_forms()
    {
        var uri = ConnectionStrings.Parse("postgresql://play%40er:p%3Ass@db.example.org:6432/games?sslmode=verify-full");
        Assert.Equal(("db.example.org", 6432, "games"), (uri.Host, uri.Port, uri.Database));
        Assert.Equal(("play@er", "p:ss"), (uri.Username, uri.Password));
        Assert.Equal(SslMode.VerifyFull, uri.SslMode);

        var keyValue = ConnectionStrings.Parse("Host=db.example.org;Username=player;Password=secret;Database=games");
        Assert.Equal(("db.example.org", 5432, "games"), (keyValue.Host, keyValue.Port, keyValue.Database));

        // A password is not an option: only a Kerberos key keeps Npgsql's default for it.
        Assert.Equal(GssEncryptionMode.Disable, ConnectionStrings.Parse("Host=db.example.org;Password=bigsstuff").GssEncryptionMode);
        Assert.Equal(GssEncryptionMode.Prefer, ConnectionStrings.Parse("Host=db.example.org;GSS Encryption Mode=Prefer").GssEncryptionMode);

        var unknown = Assert.Throws<FormatException>(() => ConnectionStrings.Parse("postgresql://u:secret@h/d?target_session_attrs=any"));
        Assert.DoesNotContain("secret", unknown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_connect_timeout_in_the_connection_string_is_kept()
    {
        Assert.Equal(ConnectionStrings.ConnectTimeoutSeconds, ConnectionStrings.Parse(TestDatabase.Url).Timeout);
        Assert.Equal(2, ConnectionStrings.Parse(TestDatabase.Url + "?connect_timeout=2").Timeout);
        Assert.Equal(ConnectionStrings.ConnectTimeoutSeconds, ConnectionStrings.Parse("Host=db.example.org").Timeout);
        Assert.Equal(7, ConnectionStrings.Parse("Host=db.example.org;Timeout=7").Timeout);
    }

    [Fact]
    public void A_server_that_vanished_is_noticed_unless_the_connection_string_says_otherwise()
    {
        string[] silent = [TestDatabase.Url, "Host=db.example.org"];
        Assert.All(silent.Select(ConnectionStrings.Parse), target => Assert.Equal(
            (true, ConnectionStrings.KeepAliveTimeSeconds, ConnectionStrings.KeepAliveIntervalSeconds),
            (target.TcpKeepAlive, target.TcpKeepAliveTime, target.TcpKeepAliveInterval)));

        Assert.False(ConnectionStrings.Parse("Host=db.example.org;TCP Keepalive=false").TcpKeepAlive);
        var given = ConnectionStrings.Parse("Host=db.example.org;TcpKeepAliveTime=90");
        Assert.Equal((90, 0), (given.TcpKeepAliveTime, given.TcpKeepAliveInterval));
    }

    [Fact]
    public async Task A_failed_migration_is_logged_and_not_retried_at_once()
    {
        TestDatabase.EnsureCreated();
        var clock = new TestClock();
        var migrator = new BrokenMigrator { Failures = 2 };
        await using var app = TestApp.Create(
            new() { [DebugLog] = "Debug" },
            services => services.AddSingleton<TimeProvider>(clock).AddSingleton<ISchemaMigrator>(migrator));
        using var client = app.Browser();
        await app.Logs.WaitForAsync("schema migration failed");

        for (var request = 0; request < 3; request++)
        {
            var refused = await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken);
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "database_unavailable"), await refused.RefusalAsync());
            Assert.Null(refused.Headers.RetryAfter);
        }

        Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/healthz", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(1, migrator.Attempts);
        Assert.Contains("schema migration failed", app.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("the migration says what went wrong", app.Logs.Text, StringComparison.Ordinal);

        // A minute later it is tried again and fails the same way: said at debug level only.
        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await client.GetAsync("/readyz", TestContext.Current.CancellationToken).StatusAsync());
        await app.Logs.WaitForAsync("schema migration failed again");
        Assert.Equal(2, migrator.Attempts);
        Assert.Equal(1, app.Logs.Count("Error schema migration failed"));

        // The next one works: the database being ready says the trouble is over.
        clock.Advance(TimeSpan.FromSeconds(61));
        await app.ReadyAsync(client);
        Assert.Equal(3, migrator.Attempts);
        Assert.Equal(1, app.Logs.Count("database ready, schemas up to date"));
    }

    [Fact]
    public async Task An_attempt_that_throws_where_nothing_should_still_ends()
    {
        // Even what cannot fail (here the log) does not leave an attempt under way for good: the pause
        // follows, and the next attempt starts once it is over.
        TestDatabase.EnsureCreated();
        var clock = new TestClock();
        using var database = new Database(
            new DatabaseOptions { Url = TestDatabase.Url },
            [new BrokenMigrator { Delay = TimeSpan.FromMilliseconds(100) }],
            clock,
            new BrokenLog());
        var first = database.Start();
        Assert.NotNull(first);
        // A request waiting for it as it throws is told the database cannot be used, not given a 500.
        Assert.Throws<DatabaseUnavailableException>(() => database.DataSource());
        await Assert.ThrowsAsync<InvalidOperationException>(() => first);

        var refused = Assert.Throws<DatabaseUnavailableException>(() => database.DataSource());
        Assert.Equal("the schema migration failed", refused.Message);
        Assert.Null(database.Start());

        clock.Advance(TimeSpan.FromSeconds(61));
        var second = database.Start();
        Assert.NotNull(second);
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task Stopping_the_app_stops_the_migration_under_way()
    {
        // An app stopped while it migrates does not leave the migration running behind it, on a database
        // the next app (the next test) uses.
        TestDatabase.EnsureCreated();
        var migrator = new EndlessMigrator();
        using var database = new Database(
            new DatabaseOptions { Url = TestDatabase.Url }, [migrator], TimeProvider.System, NullLogger<Database>.Instance);
        var attempt = database.Start();
        Assert.NotNull(attempt);
        await migrator.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        database.Dispose();

        Assert.True(attempt.IsCompleted);
        Assert.True(migrator.Stopped);
        Assert.Null(await attempt);
        Assert.Null(database.Start());
        Assert.Throws<DatabaseUnavailableException>(() => database.DataSource());
    }

    [Fact]
    public async Task A_migration_outlasts_the_command_timeout_and_stops_with_the_app()
    {
        // A statement held by a lock stands for one that rewrites years of data: every module's
        // migration waits for it well past the timeout of its connection, retries included.
        await using var app = await TestApp.StartAsync();
        var target = ConnectionStrings.Parse(TestDatabase.Url);
        target.CommandTimeout = 1;
        await using var dataSource = NpgsqlDataSource.Create(target);
        await using var holder = await dataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var held = await holder.BeginTransactionAsync(TestContext.Current.CancellationToken);
        Scalar(holder, "LOCK TABLE accounts.\"__EFMigrationsHistory\", games.\"__EFMigrationsHistory\"");
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task[] migrations = [.. app.Services.GetServices<ISchemaMigrator>().Select(m => m.MigrateAsync(dataSource, stopping.Token))];
        await Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(2, migrations.Length);
        Assert.All(migrations, migration => Assert.Null(migration.Exception));
        Assert.All(migrations, migration => Assert.False(migration.IsCompleted));

        await stopping.CancelAsync();
        foreach (var migration in migrations)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => migration.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public void A_database_that_does_not_answer_is_not_said_busy()
    {
        // A port that takes the connection and never says a word: the attempt connects until its timeout.
        // A request waiting meanwhile is not told to come back in a moment, as during a migration.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        using var database = new Database(
            new DatabaseOptions { Url = $"Host=127.0.0.1;Port={port};Database=respawn;Username=respawn;Timeout=10" },
            [], TimeProvider.System, NullLogger<Database>.Instance);
        Assert.NotNull(database.Start());

        var refused = Assert.Throws<DatabaseUnavailableException>(() => database.DataSource());
        Assert.False(refused.Busy);
        Assert.Equal("the database does not answer yet", refused.Message);
    }

    [Fact]
    public async Task Readiness_follows_the_database_once_it_was_ready()
    {
        // A database lost after the start makes the app not ready again, and ready once it is back.
        TestDatabase.Admin(
            $"DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{Role}') THEN CREATE ROLE \"{Role}\"; END IF; END $$",
            $"ALTER ROLE \"{Role}\" LOGIN PASSWORD 'readiness'");
        try
        {
            TestDatabase.Fresh(Role, owner: Role);
            var file = Path.Combine(TestFiles.Directory("secrets"), "database-url");
            await File.WriteAllTextAsync(file, TestDatabase.UrlFor(Role, Role, "readiness"), TestContext.Current.CancellationToken);
            await using var app = TestApp.Offline(file);
            using var client = app.Browser();
            await app.ReadyAsync(client);

            // The database no longer lets the app in, and its connections drop.
            TestDatabase.Admin(
                $"ALTER ROLE \"{Role}\" NOLOGIN",
                $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename = '{Role}'");
            // The connections drop a moment after they are told to: the check is asked until it says so.
            using var lost = await UntilAsync(client, HttpStatusCode.ServiceUnavailable);
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "database_unavailable"), await lost.RefusalAsync());
            Assert.Null(lost.Headers.RetryAfter);

            TestDatabase.Admin($"ALTER ROLE \"{Role}\" LOGIN");
            await app.ReadyAsync(client);
        }
        finally
        {
            TestDatabase.Admin($"ALTER ROLE \"{Role}\" NOLOGIN PASSWORD NULL");
        }
    }

    [Fact]
    public async Task A_database_lost_once_ready_is_said_once_and_its_return_once()
    {
        // Every request during the loss is answered 503; the log says the loss and the return, a line
        // each, and none of EF Core's lines, with their stacks, for each request that met the loss.
        TestDatabase.Admin(
            $"DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{Role}') THEN CREATE ROLE \"{Role}\"; END IF; END $$",
            $"ALTER ROLE \"{Role}\" LOGIN PASSWORD 'outage'");
        try
        {
            TestDatabase.Fresh(Role, owner: Role);
            var file = Path.Combine(TestFiles.Directory("secrets"), "database-url");
            await File.WriteAllTextAsync(file, TestDatabase.UrlFor(Role, Role, "outage"), TestContext.Current.CancellationToken);
            await using var app = TestApp.Offline(file);
            using var client = app.Browser();
            await app.ReadyAsync(client);

            TestDatabase.Admin(
                $"ALTER ROLE \"{Role}\" NOLOGIN",
                $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename = '{Role}'");
            // The connections drop a moment after they are told to: asked until the loss is met.
            var until = DateTime.UtcNow + TimeSpan.FromSeconds(60);
            var refusals = 0;
            while (refusals < 3)
            {
                using var answer = await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken);
                if (answer.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    Assert.Equal((HttpStatusCode.ServiceUnavailable, "database_unavailable"), await answer.RefusalAsync());
                    refusals++;
                }

                Assert.True(DateTime.UtcNow < until, "the loss was not met within a minute");
            }

            await app.Logs.WaitForAsync("database lost");
            TestDatabase.Admin($"ALTER ROLE \"{Role}\" LOGIN");
            await app.Logs.WaitForAsync("database back");
            Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).StatusAsync());

            Assert.Equal(1, app.Logs.Count("Warning database lost"));
            Assert.Equal(1, app.Logs.Count("database back"));
            Assert.DoesNotContain("An error occurred using the connection", app.Logs.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("An exception occurred", app.Logs.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("unhandled error", app.Logs.Text, StringComparison.Ordinal);
        }
        finally
        {
            TestDatabase.Admin($"ALTER ROLE \"{Role}\" NOLOGIN PASSWORD NULL");
        }
    }

    [Fact]
    public async Task Another_database_in_the_connection_string_is_not_followed()
    {
        // Only the password is taken on the fly: no request is served from a database that was not migrated.
        await using var app = await TestApp.StartAsync(); // the test database, migrated and empty
        var other = TestDatabase.Fresh("respawn_other_test"); // empty: no table at all
        var file = Path.Combine(TestFiles.Directory("secrets"), "database-url");
        await File.WriteAllTextAsync(file, TestDatabase.Url, TestContext.Current.CancellationToken);
        var logs = new LogCollector();
        using var loggers = new LoggerFactory([logs]);
        using var database = new Database(
            new DatabaseOptions { UrlFile = file }, [new AccountsSchemaMigrator(app.Services)], TimeProvider.System, loggers.CreateLogger<Database>());
        var dataSource = database.Start() is { } attempt ? await attempt ?? database.DataSource() : database.DataSource();
        await File.WriteAllTextAsync(file, other, TestContext.Current.CancellationToken);

        // Three connections at once: the pool has to open new ones, with the file naming the other database.
        var connections = new[] { dataSource.OpenConnection(), dataSource.OpenConnection(), dataSource.OpenConnection() };
        try
        {
            foreach (var connection in connections)
            {
                Assert.Equal(TestDatabase.Name, Scalar(connection, "SELECT current_database()"));
                Assert.Equal(0L, Scalar(connection, "SELECT count(*) FROM accounts.users"));
            }
        }
        finally
        {
            foreach (var connection in connections)
            {
                connection.Dispose();
            }
        }

        Assert.Equal(1, logs.Count("restart it to use the new one"));
    }

    [Fact]
    public async Task A_rotated_password_is_picked_up_without_a_restart()
    {
        // The role and its database are kept from one run to the next, set back as new; between two runs
        // the role cannot sign in, so its password, written here, opens nothing.
        TestDatabase.Admin(
            $"DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{Role}') THEN CREATE ROLE \"{Role}\"; END IF; END $$",
            $"ALTER ROLE \"{Role}\" LOGIN PASSWORD 'before-rotation'");
        try
        {
            TestDatabase.Fresh(Role, owner: Role);
            var file = Path.Combine(TestFiles.Directory("secrets"), "database-url");
            await File.WriteAllTextAsync(file, TestDatabase.UrlFor(Role, Role, "before-rotation"), TestContext.Current.CancellationToken);

            await using var app = TestApp.Offline(file);
            using var client = app.Browser();
            await app.ReadyAsync(client);
            Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).StatusAsync());

            // The operator rotates the password: the database first, then the mounted file; connections drop.
            TestDatabase.Admin(
                $"ALTER ROLE \"{Role}\" PASSWORD 'after-rotation'",
                $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename = '{Role}'");
            await File.WriteAllTextAsync(file, TestDatabase.UrlFor(Role, Role, "after-rotation"), TestContext.Current.CancellationToken);

            // The broken connection is replaced, and the new one reads the file again.
            Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).StatusAsync());
        }
        finally
        {
            TestDatabase.Admin($"ALTER ROLE \"{Role}\" NOLOGIN PASSWORD NULL");
        }
    }

    /// <summary>Asks /readyz until it answers with that status, for a minute at most.</summary>
    private static async Task<HttpResponseMessage> UntilAsync(HttpClient client, HttpStatusCode status)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            var answer = await client.GetAsync("/readyz", TestContext.Current.CancellationToken);
            if (answer.StatusCode == status)
            {
                return answer;
            }

            answer.Dispose();
            Assert.True(DateTime.UtcNow < until, $"/readyz did not answer {status} within a minute");
            await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        }
    }

    private static object? Scalar(NpgsqlConnection connection, string query)
    {
        using var command = connection.CreateCommand();
        command.CommandText = query;
        return command.ExecuteScalar();
    }

    [Fact]
    public void A_refused_sign_in_to_the_database_is_unavailability()
    {
        // What a new connection gets between a password rotation on the server and its arrival here.
        var refused = new PostgresException("password authentication failed", "FATAL", "FATAL", PostgresErrorCodes.InvalidPassword);
        Assert.True(DatabaseFailures.MeanUnavailable(new InvalidOperationException("wrapped", refused)));
        Assert.True(DatabaseFailures.MeanUnavailable(new PostgresException("shutting down", "FATAL", "FATAL", PostgresErrorCodes.AdminShutdown)));
        Assert.True(DatabaseFailures.MeanUnavailable(new PostgresException("lost", "FATAL", "FATAL", PostgresErrorCodes.ConnectionFailure)));
        Assert.True(DatabaseFailures.MeanUnavailable(new NpgsqlException("cut", new IOException("reset"))));

        var query = new PostgresException("syntax error", "ERROR", "ERROR", PostgresErrorCodes.SyntaxError);
        Assert.False(DatabaseFailures.MeanUnavailable(query));
    }

    /// <summary>A migration that fails, as many times as asked (every time by default), then works.</summary>
    private sealed class BrokenMigrator : ISchemaMigrator
    {
        private int _attempts;

        public int Failures { get; init; } = int.MaxValue;

        /// <summary>How long it works before it fails or ends.</summary>
        public TimeSpan Delay { get; init; }

        public int Attempts => Volatile.Read(ref _attempts);

        public async Task MigrateAsync(DbDataSource dataSource, CancellationToken ct)
        {
            var attempt = Interlocked.Increment(ref _attempts);
            await Task.Delay(Delay, ct);
            if (attempt <= Failures)
            {
                throw new InvalidOperationException("the migration says what went wrong");
            }
        }
    }

    /// <summary>A migration that lasts until the app stops it.</summary>
    private sealed class EndlessMigrator : ISchemaMigrator
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Stopped { get; private set; }

        public async Task MigrateAsync(DbDataSource dataSource, CancellationToken ct)
        {
            Entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            catch (OperationCanceledException)
            {
                Stopped = true;
                throw;
            }
        }
    }

    /// <summary>A log that throws on what an attempt says when it fails.</summary>
    private sealed class BrokenLog : ILogger<Database>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                throw new InvalidOperationException("the log is broken");
            }
        }
    }
}
