using System.Data.Common;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Accounts.Ports;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>A transaction of the module whose commit is answered by a lost connection.</summary>
public sealed class UnitOfWorkTests
{
    [Fact]
    public async Task A_commit_whose_answer_is_lost_is_not_made_twice()
    {
        var lost = new LostCommit();
        await using var app = await TestApp.StartAsync(services: services =>
            services.ConfigureDbContext<AccountsDbContext>(options => options.AddInterceptors(lost)));

        // The account is committed, and the connection is lost before PostgreSQL says so: the
        // transaction is asked about, not made again, which would refuse the address it has just taken.
        lost.Next();
        using var browser = app.Browser();
        Assert.Equal(HttpStatusCode.Created, await browser.RegisterAsync().StatusAsync());
        Assert.Equal(0, lost.Left);
        Assert.Equal(HttpStatusCode.OK, await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal((1, 1), await CountAsync(app));

        // A sign-in likewise: one session more, not two.
        lost.Next();
        using var other = app.Browser();
        Assert.Equal(HttpStatusCode.OK, await other.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        Assert.Equal(0, lost.Left);
        Assert.Equal((1, 2), await CountAsync(app));
    }

    [Fact]
    public async Task A_commit_still_under_way_when_its_answer_is_lost_is_waited_for_not_made_again()
    {
        var underWay = new CommitUnderWay(TestDatabase.Url);
        await using var app = await TestApp.StartAsync(services: services =>
            services.ConfigureDbContext<AccountsDbContext>(options => options.AddInterceptors(underWay)));

        // Asked about at once, the transaction is still in progress: it is waited for, found committed,
        // and the registration is not made a second time once it lands.
        underWay.Next();
        using var browser = app.Browser();
        Assert.Equal(HttpStatusCode.Created, await browser.RegisterAsync().StatusAsync());
        await underWay.Ended;
        Assert.Equal((1, 1), await CountAsync(app));
    }

    [Fact]
    public async Task A_run_inside_another_joins_its_transaction()
    {
        await using var app = await TestApp.StartAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();

        // The inner run opens no transaction of its own, which the connection would refuse; the
        // registrations' lock it asks for is the outer one's.
        var (outer, inner) = await work.RunAsync(
            serialiseRegistrations: true,
            async () =>
            {
                var outer = db.Database.CurrentTransaction;
                var inner = await work.RunAsync(
                    serialiseRegistrations: true,
                    () => Task.FromResult(db.Database.CurrentTransaction),
                    TestContext.Current.CancellationToken);
                return (outer, inner);
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(outer);
        Assert.Same(outer, inner);
    }

    [Fact]
    public async Task A_run_inside_another_cannot_take_the_registrations_lock_the_outer_did_not_take_first()
    {
        await using var app = await TestApp.StartAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        // Taken now, it would be waited for while the outer run holds its own locks.
        await Assert.ThrowsAsync<InvalidOperationException>(() => work.RunAsync(
            serialiseRegistrations: false,
            () => work.RunAsync(serialiseRegistrations: true, () => Task.FromResult(true), TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_run_inside_another_that_throws_rolls_back_the_outer_even_when_it_goes_on()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => work.RunAsync(
            serialiseRegistrations: false,
            async () =>
            {
                try
                {
                    await work.RunAsync<bool>(
                        serialiseRegistrations: false,
                        async () =>
                        {
                            await db.Sessions.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
                            throw new TimeoutException("the inner run fails after it wrote");
                        },
                        TestContext.Current.CancellationToken);
                }
                catch (TimeoutException)
                {
                    // The outer run goes on, as if nothing had happened.
                }

                return true;
            },
            TestContext.Current.CancellationToken));
        Assert.Equal((1, 1), await CountAsync(app));
    }

    [Fact]
    public async Task A_run_does_not_join_a_transaction_opened_by_hand()
    {
        await using var app = await TestApp.StartAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();

        await using var byHand = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => work.RunAsync(
            serialiseRegistrations: false, () => Task.FromResult(true), TestContext.Current.CancellationToken));
    }

    /// <summary>How many accounts, and how many sessions.</summary>
    private static async Task<(int Accounts, int Sessions)> CountAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        return (await db.Users.CountAsync(), await db.Sessions.CountAsync());
    }

    /// <summary>Loses the connection once a transaction is committed, before the app hears of it, as a
    /// network that drops at that moment would: the next commit once <see cref="Next"/> is called.</summary>
    private sealed class LostCommit : DbTransactionInterceptor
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
    /// is called: the unit of work is told the id of another transaction, which holds the lock that id
    /// names and ends, committed, once the app asks about the lost answer and waits for it, as the
    /// commit under way would.</summary>
    private sealed class CommitUnderWay(string url) : DbCommandInterceptor, IDbTransactionInterceptor
    {
        /// <summary>Takes the lock its own id names, as an attempt of the unit of work does, and says the id.</summary>
        private const string Take =
            "SELECT pg_current_xact_id()::text::bigint FROM pg_advisory_xact_lock(7305, (pg_current_xact_id()::text::bigint % 2147483648)::int)";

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
                await using var take = new NpgsqlCommand(Take, _other, _underWay);
                var id = (long)(await take.ExecuteScalarAsync(cancellationToken))!;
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
}
