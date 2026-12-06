namespace Respawn.Games.Ports;

/// <summary>The removal of the instance's answers once they are older than
/// <see cref="SnapshotRetention.InstanceAnswersKept"/>. A linked account's answers are never removed here.</summary>
public interface ISnapshotRetentionService
{
    /// <summary>Whether an answer of the instance is older than <see cref="SnapshotRetention.InstanceAnswersKept"/>.</summary>
    Task<bool> IsDueAsync(CancellationToken ct);

    /// <summary>Removes every answer of the instance older than <see cref="SnapshotRetention.InstanceAnswersKept"/>,
    /// <see cref="SnapshotRetention.Batch"/> at a time, each batch on its own. Returns how many were removed.</summary>
    Task<int> RemoveExpiredAsync(CancellationToken ct);
}
