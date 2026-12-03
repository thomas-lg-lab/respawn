namespace Respawn.Games.Tests.Support;

/// <summary>A machine's time that moves only when a test says so, with the waits made on it: what a pace
/// is measured by, for a test that must not depend on how fast the machine runs it.</summary>
internal sealed class ManualPace : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<Wait> _waits = [];

    /// <summary>Far from zero, as a machine's timestamp is: nothing may read it as a start.</summary>
    private long _ticks = TimeSpan.TicksPerDay;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        lock (_lock)
        {
            return _ticks;
        }
    }

    /// <summary>How many waits are under way: neither over nor given up.</summary>
    public int Waiting
    {
        get
        {
            lock (_lock)
            {
                return _waits.Count(wait => wait.Due is not null);
            }
        }
    }

    /// <summary>Moves the time on, and ends the waits it reaches.</summary>
    public void Advance(TimeSpan by)
    {
        List<Wait> over;
        lock (_lock)
        {
            _ticks += by.Ticks;
            over = [.. _waits.Where(wait => wait.Due <= _ticks)];
            foreach (var wait in over)
            {
                wait.Due = null;
            }
        }

        foreach (var wait in over)
        {
            wait.End();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (period != Timeout.InfiniteTimeSpan)
        {
            throw new NotSupportedException("A pace waits once; nothing here repeats.");
        }

        var wait = new Wait(this, callback, state);
        lock (_lock)
        {
            _waits.Add(wait);
        }

        wait.Change(dueTime, period);
        return wait;
    }

    private sealed class Wait(ManualPace pace, TimerCallback callback, object? state) : ITimer
    {
        /// <summary>When it ends, in the pace's ticks; null once over or given up.</summary>
        public long? Due { get; set; }

        /// <summary>Sets when it ends; one already due ends at once, as on the machine's time.</summary>
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            bool now;
            lock (pace._lock)
            {
                now = dueTime != Timeout.InfiniteTimeSpan && dueTime <= TimeSpan.Zero;
                Due = dueTime == Timeout.InfiniteTimeSpan || now ? null : pace._ticks + dueTime.Ticks;
            }

            if (now)
            {
                // On the pool, as the machine's timers do: never inside the caller that is still making it.
                ThreadPool.QueueUserWorkItem(_ => End());
            }

            return true;
        }

        public void End() => callback(state);

        public void Dispose()
        {
            lock (pace._lock)
            {
                pace._waits.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
