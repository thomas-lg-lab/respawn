using System.Globalization;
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
            try
            {
                batch = await snapshots.RemoveInstanceAnswersBeforeAsync(before, SnapshotRetention.Batch, ct);
            }
            catch (Exception ex) when (removed > 0 && ex is not OperationCanceledException)
            {
                // Each batch is removed on its own: those already gone are said with the failure.
                throw new InvalidOperationException(
                    string.Create(CultureInfo.InvariantCulture, $"{removed} answers were removed before a batch failed: {ex.Message}"), ex);
            }

            removed += batch;
        }
        while (batch == SnapshotRetention.Batch);

        return removed;
    }
}
