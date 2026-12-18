using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Respawn.Testing;

/// <summary>Loses the connection once a transaction is committed, before the app hears of it, as a
/// network that drops at that moment would: the next commit once <see cref="Next"/> is called.</summary>
internal sealed class LostCommit : DbTransactionInterceptor
{
    private int _left;

    /// <summary>How many commits are still to be lost.</summary>
    public int Left => Volatile.Read(ref _left);

    public void Next() => Interlocked.Exchange(ref _left, 1);

    public override Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken) =>
        Interlocked.CompareExchange(ref _left, 0, 1) == 1
            ? throw new NpgsqlException("the connection was lost at the commit", new IOException("connection reset"))
            : Task.CompletedTask;
}

/// <summary>A commit whose answer is lost while the server is still making it, once <see cref="Next"/>
/// is called: the unit of work is told the id of another transaction, which holds the lock an attempt
/// of the unit of work holds and ends, committed, once the app asks about the lost answer and waits
/// for it, as the commit under way would.</summary>
/// <param name="url">The test database.</param>
/// <param name="take">Takes the lock as an attempt of the module's unit of work does, and says the id
/// of the transaction that holds it.</param>
internal sealed class CommitUnderWay(string url, string take) : DbCommandInterceptor, IDbTransactionInterceptor
{
    /// <summary>The app has asked about the commit it lost.</summary>
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _armed;

    private int _lose;

    private NpgsqlConnection? _other;

    private NpgsqlTransaction? _underWay;

    /// <summary>The other transaction's end, once the answer was lost.</summary>
    public Task Ended { get; private set; } = Task.CompletedTask;

    public void Next() => Interlocked.Exchange(ref _armed, 1);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("pg_current_xact_id", StringComparison.Ordinal)
            && Interlocked.CompareExchange(ref _armed, 0, 1) == 1)
        {
            _other = TestDatabase.Open(url);
            _underWay = await _other.BeginTransactionAsync(cancellationToken);
            await using var taking = new NpgsqlCommand(take, _other, _underWay);
            var id = (long)(await taking.ExecuteScalarAsync(cancellationToken))!;
            command.CommandText = "SELECT @id AS \"Value\"";
            command.Parameters.Clear();
            command.Parameters.Add(new NpgsqlParameter<long>("id", id));
            Interlocked.Exchange(ref _lose, 1);
        }
        else if (command.CommandText.Contains("pg_xact_status", StringComparison.Ordinal) && _underWay is not null)
        {
            _asked.TrySetResult();
        }

        return result;
    }

    public Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref _lose, 0, 1) != 1)
        {
            return Task.CompletedTask;
        }

        Ended = EndAsync();
        throw new NpgsqlException("the connection was lost at the commit", new IOException("connection reset"));
    }

    /// <summary>Commits once the app's question about the lost commit waits behind this transaction:
    /// the commit is still under way when it is asked about, whatever the pace of the machine.</summary>
    private async Task EndAsync()
    {
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _asked.Task.WaitAsync(deadline.Token);

            // Watched from a connection of its own, out of any transaction: each look is a new
            // snapshot of the server's activity, and the question is told from any other statement
            // that waits behind this transaction meanwhile.
            await using var watch = TestDatabase.Open(url);
            await using var waiting = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE query LIKE '%pg_xact_status(%' AND @holder = ANY (pg_blocking_pids(pid)))", watch);
            waiting.Parameters.Add(new NpgsqlParameter<int>("holder", _other!.ProcessID));
            while (!(bool)(await waiting.ExecuteScalarAsync(deadline.Token))!)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);
            }
        }
        finally
        {
            await _underWay!.CommitAsync();
            await _underWay.DisposeAsync();
            await _other!.DisposeAsync();
        }
    }
}
