namespace Respawn.Games.Api;

/// <summary>
/// What a reading made on request tells the schedules that work from a library (its covers, its tags,
/// its game data, its wishlist, its yearly reviews, its prices): look now, not at your next turn. A
/// library read for the first time then starts to have them within seconds, not minutes. It moves a
/// look forward and nothing else: what is due, and how much one turn takes, stay the core's to say, and
/// a schedule hears one wake a period, the others left to its next turn.
/// </summary>
public interface IScheduleWake
{
    /// <summary>Ends at the next wake. A schedule takes it before it looks, so that a wake that comes
    /// during the look is not lost.</summary>
    Task Next { get; }

    void Wake();
}

internal sealed class ScheduleWake : IScheduleWake
{
    private TaskCompletionSource _next = New();

    public Task Next => Volatile.Read(ref _next).Task;

    public void Wake() => Interlocked.Exchange(ref _next, New()).TrySetResult();

    private static TaskCompletionSource New() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
