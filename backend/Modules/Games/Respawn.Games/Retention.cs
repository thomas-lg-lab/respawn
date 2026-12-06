namespace Respawn.Games;

/// <summary>How long the sources' answers are kept. A linked account's answers make its history and stay
/// until it is unlinked. The instance's own answers (the game database's, the stores' tags and their names)
/// are asked again on their own schedules, and nothing reads them once they are read: they are kept for a
/// while, to read one again if what was made of it turns out wrong, then removed.</summary>
public static class SnapshotRetention
{
    /// <summary>How long an answer of the instance is kept: three times what the schedules wait before
    /// they ask again (30 days).</summary>
    public static readonly TimeSpan InstanceAnswersKept = TimeSpan.FromDays(90);

    /// <summary>How many answers one statement removes: an instance that kept years of them is cleared
    /// a batch at a time, never under one long lock.</summary>
    public const int Batch = 500;

    /// <summary>The answers of the instance taken before this moment are removed.</summary>
    public static DateTimeOffset ExpiredBefore(DateTimeOffset now) => now - InstanceAnswersKept;
}
