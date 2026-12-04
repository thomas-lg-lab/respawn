using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Respawn.Accounts.Api;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>What the module does on a schedule rather than at each sign-in.</summary>
public sealed class UpkeepTests
{
    [Fact]
    public async Task Expired_sessions_are_deleted_by_the_schedule_not_by_a_sign_in()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        var account = (await browser.RegisterAsync().JsonAsync()).GetProperty("id").GetGuid();
        var expired = Guid.CreateVersion7();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
            db.Sessions.Add(new Session
            {
                Id = expired,
                UserId = account,
                TokenHash = new string('0', 64),
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-40),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-10),
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // A sign-in reads no other session than its own: the expired one stays until the schedule's turn.
        using var other = app.Browser();
        Assert.Equal(HttpStatusCode.OK, await other.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        Assert.Contains(expired, await SessionsAsync(app));

        Assert.True(await UpkeepAsync(app));
        var left = await SessionsAsync(app);
        Assert.DoesNotContain(expired, left);
        Assert.Equal(2, left.Count);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Without_a_database_the_schedule_says_its_trouble_once_and_the_app_goes_on()
    {
        await using var app = TestApp.Offline();
        using var browser = app.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/healthz", TestContext.Current.CancellationToken)).StatusCode);

        Assert.False(await UpkeepAsync(app));
        Assert.False(await UpkeepAsync(app));

        Assert.Equal(1, app.Logs.Count("accounts upkeep: did not end"));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/healthz", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_first_turn_comes_soon_after_the_start_then_one_every_period()
    {
        await using var app = await TestApp.StartAsync();
        var timers = new HandTimers();
        using var upkeep = new AccountsUpkeep(
            app.Services.GetRequiredService<IServiceScopeFactory>(), timers, NullLogger<AccountsUpkeep>.Instance);
        await upkeep.StartAsync(TestContext.Current.CancellationToken);

        // Asked for a first turn a few minutes after the start, not an hour: an app restarted more often
        // than that still makes its turns.
        var timer = await timers.Created;
        Assert.Equal(AccountsUpkeep.Soon, timer.Due);
        Assert.True(AccountsUpkeep.Soon < AccountsUpkeep.Period);

        // Once one ended, the next ones are a period apart.
        timer.Fire();
        await timer.Changed.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal((AccountsUpkeep.Period, AccountsUpkeep.Period), (timer.Due, timer.Every));
        await upkeep.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_turn_that_did_not_end_is_tried_again_soon_not_a_period_later()
    {
        await using var app = TestApp.Offline();
        var timers = new HandTimers();
        using var upkeep = new AccountsUpkeep(
            app.Services.GetRequiredService<IServiceScopeFactory>(), timers, NullLogger<AccountsUpkeep>.Instance);
        await upkeep.StartAsync(TestContext.Current.CancellationToken);

        // No database: the first turn fails, and an app restarted within the hour would otherwise never
        // see one end.
        var timer = await timers.Created;
        timer.Fire();
        await timer.Changed.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal((AccountsUpkeep.Soon, AccountsUpkeep.Soon), (timer.Due, timer.Every));
        await upkeep.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A clock whose timers run when the test fires them, and say what they were asked.</summary>
    private sealed class HandTimers : TimeProvider
    {
        private readonly TaskCompletionSource<HandTimer> _created = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<HandTimer> Created => _created.Task;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new HandTimer(callback, state, dueTime, period);
            _created.TrySetResult(timer);
            return timer;
        }
    }

    private sealed class HandTimer(TimerCallback callback, object? state, TimeSpan due, TimeSpan every) : ITimer
    {
        private readonly TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TimeSpan Due { get; private set; } = due;

        public TimeSpan Every { get; private set; } = every;

        /// <summary>Done once the timer was given another rhythm.</summary>
        public Task Changed => _changed.Task;

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            (Due, Every) = (dueTime, period);
            _changed.TrySetResult();
            return true;
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    internal static Task<bool> UpkeepAsync(TestApp app) =>
        Assert.Single(app.Services.GetServices<IHostedService>().OfType<AccountsUpkeep>()).TurnAsync(CancellationToken.None);

    private static async Task<List<Guid>> SessionsAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Sessions.Select(s => s.Id).ToListAsync();
    }
}
