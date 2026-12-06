using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Respawn.Games.Ports;

namespace Respawn.Games.Api;

/// <summary>
/// The instance's answers removed once they are older than <see cref="SnapshotRetention.InstanceAnswersKept"/>:
/// every hour it asks whether one is (<see cref="ISnapshotRetentionService.IsDueAsync"/>) and has them
/// removed. A linked account's answers are never touched. Whatever happens here, the sync goes on.
/// </summary>
internal sealed class SnapshotRetentionScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SnapshotRetentionScheduler> logger)
    : DueScheduler<string>(scopes, clock, logger, Period, "retention")
{
    public static readonly TimeSpan Period = TimeSpan.FromHours(1);

    /// <summary>The one thing this schedule takes care of.</summary>
    private const string InstanceAnswers = "instance answers";

    protected override async Task<IReadOnlyList<string>> DueAsync(IServiceProvider services, CancellationToken ct) =>
        await services.GetRequiredService<ISnapshotRetentionService>().IsDueAsync(ct) ? [InstanceAnswers] : [];

    protected override async Task<Turn?> RunAsync(IServiceProvider services, string key, CancellationToken ct) =>
        await services.GetRequiredService<ISnapshotRetentionService>().RemoveExpiredAsync(ct) is var removed and > 0
            ? new Turn(string.Create(CultureInfo.InvariantCulture, $"removed {removed} answers older than {SnapshotRetention.InstanceAnswersKept.TotalDays} days"))
            : null;

    protected override string Subject(string key) => key;

    protected override string Recovered => "are removed again";
}
