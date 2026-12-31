using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Respawn.Games.Api;

namespace Respawn.Games.Tests;

/// <summary>A schedule woken before its period is over. No app: a schedule whose looks the test holds.</summary>
public sealed class ScheduleWakeTests
{
    [Fact]
    public async Task A_wake_that_comes_during_a_look_gives_one_more_look()
    {
        var wake = new ScheduleWake();
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var schedule = new Held(services.GetRequiredService<IServiceScopeFactory>(), wake);
        await schedule.StartAsync(TestContext.Current.CancellationToken);

        wake.Wake();
        Assert.True(await schedule.Started.WaitAsync(Patience, TestContext.Current.CancellationToken));

        // What this one tells of may have come after the look read what is due.
        wake.Wake();
        schedule.Go.Release();
        Assert.True(await schedule.Started.WaitAsync(Patience, TestContext.Current.CancellationToken));

        schedule.Go.Release();
        await schedule.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, schedule.Looks);
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>A schedule with nothing due, whose every look waits for the test.</summary>
    private sealed class Held(IServiceScopeFactory scopes, IScheduleWake wake)
        : DueScheduler<string>(scopes, TimeProvider.System, NullLogger.Instance, TimeSpan.FromHours(1), "held", wake)
    {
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
