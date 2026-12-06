using Respawn.Games.Ports;

namespace Respawn.Games.Services;

/// <summary>The instance's answers removed once they are old enough (<see cref="SnapshotRetention"/>).</summary>
public sealed class SnapshotRetentionService(ISnapshotStore snapshots, TimeProvider clock) : ISnapshotRetentionService
{
    public Task<bool> IsDueAsync(CancellationToken ct) =>
        snapshots.AnyInstanceAnswerBeforeAsync(SnapshotRetention.ExpiredBefore(clock.GetUtcNow()), ct);

    public async Task<int> RemoveExpiredAsync(CancellationToken ct)
    {
        // One moment for the whole run: answers taken while it runs are not chased.
        var before = SnapshotRetention.ExpiredBefore(clock.GetUtcNow());
        var removed = 0;
        int batch;
        do
        {
            batch = await snapshots.RemoveInstanceAnswersBeforeAsync(before, SnapshotRetention.Batch, ct);
            removed += batch;
        }
        while (batch == SnapshotRetention.Batch);

        return removed;
    }
}
