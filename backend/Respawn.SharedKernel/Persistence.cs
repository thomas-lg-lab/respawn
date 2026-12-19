using System.Data.Common;

namespace Respawn.SharedKernel;

/// <summary>The one PostgreSQL database of the app, which the host connects to. Each module keeps its
/// tables in a schema of its own and never reads another module's.</summary>
public interface IConnectionSource
{
    /// <summary>The data source, once connected and migrated: a call while that is not done starts it, or
    /// waits a moment for it. Throws while the database cannot be used; the host answers 503 for it.</summary>
    DbDataSource DataSource();

    /// <summary>Starts connecting and migrating in the background, unless it is under way, done, or waiting
    /// out the pause after a failure. Returns at once.</summary>
    void Start();

    /// <summary>Whether the database can be used and answers now, for a readiness check: throws as
    /// <see cref="DataSource"/> does, and also once the database that was ready no longer answers.</summary>
    Task CheckAsync(CancellationToken ct);

    /// <summary>Tells that a use of the database that was ready failed for want of it (a connection refused
    /// or lost): the loss is said once, then its return once, whatever the number of failures between.</summary>
    void Lost(Exception failure);
}

/// <summary>No connection string yet, the database does not answer, or a schema could not be migrated:
/// what <see cref="IConnectionSource.DataSource"/> throws while the database cannot be used.</summary>
/// <param name="message">Why, in a few words.</param>
/// <param name="inner">What the driver or the migration said, if anything.</param>
/// <param name="busy">Only that the database's schemas are being migrated right now, once connected to:
/// nothing is known to be wrong, and the database is most likely ready a moment later.</param>
public sealed class DatabaseUnavailableException(string message, Exception? inner = null, bool busy = false)
    : Exception(message, inner)
{
    /// <summary>Whether this only says that the database's schemas are being migrated right now.</summary>
    public bool Busy { get; } = busy;

    /// <summary>Whether a failure is one, or was caused by one.</summary>
    public static bool Among(Exception? failure) => Find(failure) is not null;

    /// <summary>Whether a failure only says that the database's schemas were being migrated at that moment.</summary>
    public static bool OnlyBusy(Exception? failure) => Find(failure) is { Busy: true };

    private static DatabaseUnavailableException? Find(Exception? failure)
    {
        for (var cause = failure; cause is not null; cause = cause.InnerException)
        {
            if (cause is DatabaseUnavailableException unavailable)
            {
                return unavailable;
            }
        }

        return null;
    }
}

/// <summary>A module's schema migrations. The host runs every module's when it first connects.</summary>
public interface ISchemaMigrator
{
    /// <summary>Brings the module's schema to its latest migration. Safe to run at every start; stopped
    /// when the app stops.</summary>
    Task MigrateAsync(DbDataSource dataSource, CancellationToken ct);
}
