namespace Respawn.Testing;

/// <summary>The app's clock, set by a test: time passes when the test says so. It starts tomorrow at
/// 10:00 UTC, so that nothing the app dates (a cookie's expiry, a reading) is already past for the test's
/// browser, and a day that starts in the early hours (the sync's) is well under way.</summary>
internal sealed class TestClock : TimeProvider
{
    private readonly Lock _lock = new();
    private DateTimeOffset _now = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(1).AddHours(10);

    public DateTimeOffset Now
    {
        get
        {
            lock (_lock)
            {
                return _now;
            }
        }

        set
        {
            lock (_lock)
            {
                _now = value;
            }
        }
    }

    /// <summary>How far the clock moves after each reading: zero by default, the clock then stands still
    /// until moved. More, and two things done one after the other are not done at the same moment.</summary>
    public TimeSpan Step { get; init; }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            var now = _now;
            _now += Step;
            return now;
        }
    }

    public void Advance(TimeSpan by)
    {
        lock (_lock)
        {
            _now += by;
        }
    }

    /// <summary>Moves to the same hour of the next day.</summary>
    public void NextDay() => Advance(TimeSpan.FromDays(1));
}
