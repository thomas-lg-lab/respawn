using System.Data.Common;
using Microsoft.Extensions.Logging;
using Npgsql;
using Respawn.SharedKernel;

namespace Respawn.Persistence;

/// <summary>What a failure says of the database.</summary>
public static class DatabaseFailures
{
    /// <summary>Whether an exception, or one it wraps, says the database cannot be reached right now
    /// (as opposed to a query it refused). A refused sign-in counts: it is what a new connection gets
    /// while a rotated password has reached the server and not yet this app.</summary>
    public static bool MeanUnavailable(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DatabaseUnavailableException or NpgsqlException { IsTransient: true }
                or PostgresException { SqlState: PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification }
                || (current is NpgsqlException && current is not PostgresException))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// The app's one PostgreSQL database: connected to, and every module's schema migrated, by an attempt
/// that runs in the background. The first is started with the app (the host calls <see cref="Start"/>); after
/// a failure, the next is started by the first request, or readiness check, that needs the database once
/// a pause is over.
///
/// The app must start, and /healthz answer, before the database is reachable: an attempt never holds
/// the start. A request that needs the database while an attempt is under way waits a moment for it,
/// then is answered 503 as busy, with a Retry-After the front follows: a long migration (one that
/// rewrites data) holds no request, and no request stops it. A request arriving during the pause after a
/// failure is answered 503 at once.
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

    private readonly Lock _gate = new();
    private volatile NpgsqlDataSource? _dataSource;
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue;
    private string? _notFollowed; // the changed connection string already warned about
    private Task<NpgsqlDataSource?>? _attempt; // the attempt under way, until it ends
    private string _failure = "the database is not available yet"; // why the last attempt failed
    private bool _disposed; // an attempt that ends after the app stopped keeps nothing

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

            return _attempt = Task.Run(() => Attempt(text));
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

        if (!attempt.Wait(Patience))
        {
            throw new DatabaseUnavailableException("the database is being connected to and its schemas migrated", busy: true);
        }

        return attempt.Result ?? throw new DatabaseUnavailableException(_failure);
    }

    /// <summary>One attempt: connects, then migrates every module's schema. The data source once it is
    /// ready; null when it failed, said in the log, and not tried again before the pause is over.</summary>
#pragma warning disable CA1031 // whatever a migration throws, it is said and the next attempt waits
    private NpgsqlDataSource? Attempt(string text)
    {
        NpgsqlDataSource? candidate = null;
        try
        {
            candidate = Build(ConnectionStrings.Parse(text));
            using var connection = candidate.OpenConnection();
        }
        catch (Exception ex)
        {
            candidate?.Dispose();
            // The driver's message names the host and the reason, never the password.
            logger.LogWarning("database unreachable: {Reason}", FirstLine(ex));
            return Failed("the database does not answer", Retry);
        }

        try
        {
            foreach (var migrator in migrators)
            {
                migrator.Migrate(candidate);
            }
        }
        catch (Exception ex)
        {
            candidate.Dispose();
            logger.LogError(ex, "schema migration failed, next attempt in {Seconds} s", MigrationRetry.TotalSeconds);
            return Failed("the schema migration failed", MigrationRetry);
        }

        lock (_gate)
        {
            _attempt = null;
            if (_disposed)
            {
                candidate.Dispose();
                return null;
            }

            _dataSource = candidate;
        }

        logger.LogInformation("database ready, schemas up to date");
        return candidate;
    }
#pragma warning restore CA1031

    private NpgsqlDataSource? Failed(string failure, TimeSpan pause)
    {
        lock (_gate)
        {
            _failure = failure;
            _retryAt = clock.GetUtcNow() + pause;
            _attempt = null;
        }

        return null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _dataSource?.Dispose();
            _dataSource = null;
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

    private static string FirstLine(Exception exception)
    {
        var line = exception.Message.Split('\n', 2)[0].Trim();
        return line.Length > 0 ? line : exception.GetType().Name;
    }
}
