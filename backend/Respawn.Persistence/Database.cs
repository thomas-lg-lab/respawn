using System.Data.Common;
using Microsoft.Extensions.Logging;
using Npgsql;
using Respawn.SharedKernel;

namespace Respawn.Persistence;

/// <summary>What a failure says of the database.</summary>
public static class DatabaseFailures
{
    /// <summary>Whether an exception, or one it wraps, says the database cannot be reached right now
    /// (as opposed to a query it refused, even one worth retrying: a deadlock or a full disk is an error
    /// to log, not an outage). A refused sign-in counts: it is what a new connection gets while a
    /// rotated password has reached the server and not yet this app.</summary>
    public static bool MeanUnavailable(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DatabaseUnavailableException
                || (current is NpgsqlException && current is not PostgresException)
                || (current is PostgresException { SqlState: var state } && SaysUnreachable(state)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A connection lost (class 08), a server shutting down or not yet taking connections
    /// (57P), a sign-in refused (28).</summary>
    private static bool SaysUnreachable(string state) =>
        state.StartsWith("08", StringComparison.Ordinal)
        || state.StartsWith("57P", StringComparison.Ordinal)
        || state.StartsWith("28", StringComparison.Ordinal);
}

/// <summary>
/// The app's one PostgreSQL database: connected to, and every module's schema migrated, by an attempt
/// that runs in the background. The first is started with the app (the host calls <see cref="Start"/>); after
/// a failure, the next is started by the first request, or readiness check, that needs the database once
/// a pause is over.
///
/// The app must start, and /healthz answer, before the database is reachable: an attempt never holds
/// the start. A request that needs the database while an attempt is under way waits a moment for it.
/// If the attempt has connected and is migrating, the request is then answered 503 as busy, with a
/// Retry-After the front follows: a long migration (one that rewrites data) holds no request, and no
/// request stops it. If it is still connecting, the database does not answer yet, which may last as long
/// as the connection's timeout: the request is answered 503 without Retry-After. A request arriving
/// during the pause after a failure is answered 503 at once.
///
/// A trouble that lasts is said once: an attempt that fails as the previous one did is said at debug
/// level only, so a readiness probe that asks every few seconds does not fill the log; the database
/// being ready says it is over. A database lost once it was ready is said once too, when a request or a
/// readiness check first finds it gone (<see cref="Lost"/>); it is then asked every few seconds, and
/// said back once it answers. Stopping the app stops an attempt or a watch under way.
///
/// The password may be rotated while the app runs: the connection string is read again for every new
/// connection and its password is used. Another host, database or user is not followed, it needs a
/// restart.
/// </summary>
internal sealed class Database(
    DatabaseOptions options,
    IEnumerable<ISchemaMigrator> migrators,
    TimeProvider clock,
    ILogger<Database> logger) : IConnectionSource, IDisposable
{
    /// <summary>Pause before another attempt after a failure. Requests arriving meanwhile are answered
    /// 503 at once.</summary>
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MigrationRetry = TimeSpan.FromSeconds(60);

    /// <summary>How long a request waits for the attempt under way. Enough for a connection that works
    /// and schemas already up to date; an attempt that drags on must not hold a thread per waiting
    /// request.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a readiness check waits for the database to answer once it was ready: a probe
    /// is given an answer well within its own timeout.</summary>
    private static readonly TimeSpan CheckPatience = TimeSpan.FromSeconds(2);

    /// <summary>How long stopping the app waits for the attempt it stopped to end.</summary>
    private static readonly TimeSpan StopPatience = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();
    private volatile NpgsqlDataSource? _dataSource;
    private volatile bool _migrating; // the attempt under way has connected, and migrates
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue;
    private string? _notFollowed; // the changed connection string already warned about
    private Task<NpgsqlDataSource?>? _attempt; // the attempt under way, until it ends
    private string _failure = "the database is not available yet"; // why the last attempt failed
    private string? _said; // the trouble last said in the log, until the database is ready
    private bool _disposed; // an attempt that ends after the app stopped keeps nothing
    private Task? _watch; // the database that was ready was lost, and is asked until it answers again

    DbDataSource IConnectionSource.DataSource() => DataSource();

    void IConnectionSource.Start() => Start();

    /// <summary>Starts an attempt when none is under way, the database is not ready, one is configured
    /// and no pause is running. Returns the attempt under way, or null.</summary>
    public Task<NpgsqlDataSource?>? Start()
    {
        lock (_gate)
        {
            if (_dataSource is not null || _disposed)
            {
                return null;
            }

            if (_attempt is not null)
            {
                return _attempt;
            }

            if (clock.GetUtcNow() < _retryAt || options.Resolve() is not { } text)
            {
                return null;
            }

            var stopping = _stopping.Token;
            return _attempt = Task.Run(() => AttemptAsync(text, stopping), CancellationToken.None);
        }
    }

    /// <exception cref="DatabaseUnavailableException">The database cannot be used yet.</exception>
    public NpgsqlDataSource DataSource()
    {
        if (_dataSource is { } ready)
        {
            return ready;
        }

        if (Start() is not { } attempt)
        {
            if (_dataSource is { } now)
            {
                return now;
            }

            // Within the pause after a failure: why it failed.
            throw new DatabaseUnavailableException(options.Resolve() is null ? "no database is configured" : _failure);
        }

        bool ended;
        try
        {
            ended = attempt.Wait(Patience);
        }
        catch (AggregateException)
        {
            // The attempt threw where nothing should: it is over all the same, and its pause set.
            throw new DatabaseUnavailableException(_failure);
        }

        if (!ended)
        {
            // Busy only once connected: a connection still under way may be one to a host that never answers.
            throw _migrating
                ? new DatabaseUnavailableException("the database's schemas are being migrated", busy: true)
                : new DatabaseUnavailableException("the database does not answer yet");
        }

        return attempt.IsCompletedSuccessfully && attempt.Result is { } done
            ? done
            : throw new DatabaseUnavailableException(_failure);
    }

    /// <exception cref="DatabaseUnavailableException">The database cannot be used, or no longer answers.</exception>
    public async Task CheckAsync(CancellationToken ct)
    {
        var source = DataSource();
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(CheckPatience);
        try
        {
            await using var command = source.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(patience.Token);
        }
#pragma warning disable CA1031 // whatever stops "SELECT 1" from answering, the database is not ready
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Said once, by Lost: a probe asks every few seconds.
            Lost(ex);
            throw new DatabaseUnavailableException("the database does not answer", ex);
        }
#pragma warning restore CA1031
    }

    /// <summary>Says the loss and starts watching for the return, unless a watch is under way. Before the
    /// database was first ready, the attempts say what goes wrong.</summary>
    public void Lost(Exception failure)
    {
        lock (_gate)
        {
            if (_dataSource is not { } source || _watch is not null || _disposed)
            {
                return;
            }

            logger.LogWarning("database lost: {Reason}; said again once it answers", DriverReason(failure));
            var stopping = _stopping.Token;
            _watch = Task.Run(() => WatchAsync(source, stopping), CancellationToken.None);
        }
    }

    /// <summary>Asks the database every few seconds until it answers, and says so.</summary>
#pragma warning disable CA1031 // whatever stops "SELECT 1" from answering, the database is still gone
    private async Task WatchAsync(NpgsqlDataSource source, CancellationToken stopping)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Retry, clock, stopping);
                try
                {
                    using var patience = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    patience.CancelAfter(CheckPatience);
                    await using var command = source.CreateCommand("SELECT 1");
                    await command.ExecuteScalarAsync(patience.Token);
                    logger.LogInformation("database back");
                    return;
                }
                catch (Exception) when (!stopping.IsCancellationRequested)
                {
                }
            }
        }
        catch (Exception) when (stopping.IsCancellationRequested)
        {
        }
        finally
        {
            lock (_gate)
            {
                _watch = null;
            }
        }
    }
#pragma warning restore CA1031

    /// <summary>One attempt: connects, then migrates every module's schema. The data source once it is
    /// ready; null when it failed, said in the log, and not tried again before the pause is over. Whatever
    /// happens, it ends with no attempt under way.</summary>
#pragma warning disable CA1031 // whatever a migration throws, it is said and the next attempt waits
    private async Task<NpgsqlDataSource?> AttemptAsync(string text, CancellationToken stopping)
    {
        NpgsqlDataSource? candidate = null;
        NpgsqlDataSource? ready = null;
        // What a failure is, at each step: set before the step, cleared once the database is ready.
        (string Reason, TimeSpan Pause)? failed = ("the database does not answer", Retry);
        try
        {
            try
            {
                candidate = Build(ConnectionStrings.Parse(text));
                await using (await candidate.OpenConnectionAsync(stopping))
                {
                }
            }
            catch (Exception ex) when (!stopping.IsCancellationRequested)
            {
                // The driver's message names the host and the reason, never the password.
                var reason = FirstLine(ex);
                Say($"unreachable: {reason}", () => logger.LogWarning("database unreachable: {Reason}", reason),
                    () => logger.LogDebug("database still unreachable: {Reason}", reason));
                return null;
            }

            _migrating = true;
            failed = ("the schema migration failed", MigrationRetry);
            try
            {
                foreach (var migrator in migrators)
                {
                    await migrator.MigrateAsync(candidate, stopping);
                }
            }
            catch (Exception ex) when (!stopping.IsCancellationRequested)
            {
                Say($"migration: {ex.GetType().FullName}: {FirstLine(ex)}",
                    () => logger.LogError(ex, "schema migration failed, next attempt in {Seconds} s", MigrationRetry.TotalSeconds),
                    () => logger.LogDebug("schema migration failed again, next attempt in {Seconds} s: {Reason}", MigrationRetry.TotalSeconds, FirstLine(ex)));
                return null;
            }

            lock (_gate)
            {
                if (!_disposed)
                {
                    _dataSource = ready = candidate;
                    candidate = null;
                    failed = null;
                    _said = null;
                }
            }

            if (ready is not null)
            {
                logger.LogInformation("database ready, schemas up to date");
            }

            return ready;
        }
        catch (Exception) when (stopping.IsCancellationRequested)
        {
            // The app stops: nothing to say, nothing kept.
            return null;
        }
        finally
        {
            candidate?.Dispose();
            lock (_gate)
            {
                if (failed is var (reason, pause))
                {
                    _failure = reason;
                    _retryAt = clock.GetUtcNow() + pause;
                }

                _migrating = false;
                _attempt = null;
            }
        }
    }
#pragma warning restore CA1031

    /// <summary>Says a trouble once: the first time, or when it is not the one said last; again, at debug
    /// level only.</summary>
    private void Say(string trouble, Action first, Action again)
    {
        bool repeated;
        lock (_gate)
        {
            repeated = _said == trouble;
            _said = trouble;
        }

        (repeated ? again : first)();
    }

    /// <summary>Stops the attempt and the watch under way, waits a moment for them to end, and lets the data
    /// source go.</summary>
    public void Dispose()
    {
        Task? attempt;
        Task? watch;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            attempt = _attempt;
            watch = _watch;
        }

        _stopping.Cancel();
        var ended = (attempt is null || WaitQuietly(attempt)) & (watch is null || WaitQuietly(watch));
        lock (_gate)
        {
            _dataSource?.Dispose();
            _dataSource = null;
        }

        // An attempt or a watch that did not end in time still holds the token: it is let go with the app.
        if (ended)
        {
            _stopping.Dispose();
        }
    }

    /// <summary>Waits a moment for a stopped attempt, whatever it ended with.</summary>
    private static bool WaitQuietly(Task attempt)
    {
        try
        {
            return attempt.Wait(StopPatience);
        }
        catch (AggregateException)
        {
            return true;
        }
    }

    private NpgsqlDataSource Build(NpgsqlConnectionStringBuilder target)
    {
        var password = target.Password;
        if (password is null)
        {
            return new NpgsqlDataSourceBuilder(target.ConnectionString).Build();
        }

        // Npgsql asks for the password each time it opens a connection: the one place a rotation can
        // be followed. The data source itself never holds it.
        var withoutPassword = WithoutPassword(target);
        var builder = new NpgsqlDataSourceBuilder(withoutPassword);
        builder.UsePasswordProvider(
            _ => CurrentPassword(withoutPassword, password),
            (_, _) => ValueTask.FromResult(CurrentPassword(withoutPassword, password)));
        return builder.Build();
    }

    /// <summary>The password as it is now, when the connection string still names the same server,
    /// database and user. Nothing else is followed: a connection string naming another host or database
    /// would send some requests there, to schemas that were never migrated.</summary>
    private string CurrentPassword(string target, string password)
    {
        try
        {
            var text = options.Resolve();
            if (text is null)
            {
                return password;
            }

            var current = ConnectionStrings.Parse(text);
            if (current.Password is null)
            {
                return password;
            }

            if (WithoutPassword(current) == target)
            {
                return current.Password;
            }

            if (text != _notFollowed)
            {
                _notFollowed = text;
                logger.LogWarning(
                    "the connection string now names another host, database, user or option: only a new "
                    + "password is followed while the app runs, restart it to use the new one");
            }
        }
        catch (FormatException)
        {
            // Not a connection string: keep connecting with the one the data source was built with.
        }

        return password;
    }

    private static string WithoutPassword(NpgsqlConnectionStringBuilder builder)
    {
        var copy = new NpgsqlConnectionStringBuilder(builder.ConnectionString);
        copy.Remove("Password");
        return copy.ConnectionString;
    }

    /// <summary>What the driver said of a failure, the first exception of its own in the chain: what wraps
    /// it (EF Core's) only says that something failed.</summary>
    private static string DriverReason(Exception failure)
    {
        for (var current = failure; current is not null; current = current.InnerException)
        {
            if (current is NpgsqlException)
            {
                return FirstLine(current);
            }
        }

        return FirstLine(failure);
    }

    private static string FirstLine(Exception exception)
    {
        var line = exception.Message.Split('\n', 2)[0].Trim();
        return line.Length > 0 ? line : exception.GetType().Name;
    }
}
