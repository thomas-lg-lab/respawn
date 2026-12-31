using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Respawn.Games.Api;
using Respawn.Testing;

namespace Respawn.Games.Tests;

/// <summary>A schedule woken before its period is over. No app: a schedule whose looks the test holds.</summary>
public sealed class ScheduleWakeTests
{
    [Fact]
    public async Task A_wake_that_comes_during_a_look_gives_one_more_look_once_a_period_has_passed()
    {
        var (wake, clock) = (new ScheduleWake(), new TestClock());
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var schedule = new Held(services.GetRequiredService<IServiceScopeFactory>(), clock, wake);
        await schedule.StartAsync(TestContext.Current.CancellationToken);

        wake.Wake();
        Assert.True(await schedule.Started.WaitAsync(Patience, TestContext.Current.CancellationToken));

        // What this one tells of may have come after the look read what is due.
        clock.Advance(Held.Period);
        wake.Wake();
        schedule.Go.Release();
        Assert.True(await schedule.Started.WaitAsync(Patience, TestContext.Current.CancellationToken));

        schedule.Go.Release();
        await schedule.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, schedule.Looks);
    }

    [Fact]
    public async Task A_schedule_hears_one_wake_a_period()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var schedule = new Held(services.GetRequiredService<IServiceScopeFactory>(), new TestClock(), new ScheduleWake());
        var first = DateTimeOffset.UnixEpoch;

        Assert.True(schedule.Hears(first));
        Assert.False(schedule.Hears(first + Held.Period - TimeSpan.FromSeconds(1)));
        Assert.True(schedule.Hears(first + Held.Period));
        Assert.False(schedule.Hears(first + Held.Period + TimeSpan.FromSeconds(1)));
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>A schedule with nothing due, whose every look waits for the test.</summary>
    private sealed class Held(IServiceScopeFactory scopes, TimeProvider clock, IScheduleWake wake)
        : DueScheduler<string>(scopes, clock, NullLogger.Instance, Period, "held", wake)
    {
        public static readonly TimeSpan Period = TimeSpan.FromHours(1);

        public SemaphoreSlim Started { get; } = new(0);

        public SemaphoreSlim Go { get; } = new(0);

        public int Looks { get; private set; }

        protected override async Task<IReadOnlyList<string>> DueAsync(IServiceProvider services, CancellationToken ct)
        {
            Looks++;
            Started.Release();
            await Go.WaitAsync(ct);
            return [];
        }

        protected override Task<Turn?> RunAsync(IServiceProvider services, string key, CancellationToken ct) =>
            Task.FromResult<Turn?>(null);

        protected override string Subject(string key) => key;

        public override void Dispose()
        {
            Started.Dispose();
            Go.Dispose();
            base.Dispose();
        }
    }
}
