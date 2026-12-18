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
        var underWay = new CommitUnderWay(
            TestDatabase.Url,
            $"SELECT pg_current_xact_id()::text::bigint FROM pg_advisory_xact_lock({EfUnitOfWork.RegistrationLock}, (pg_current_xact_id()::text::bigint % 2147483648)::int)");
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
}
