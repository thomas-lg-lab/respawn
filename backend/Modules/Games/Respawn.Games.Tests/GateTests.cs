namespace Respawn.Games.Tests;

/// <summary>The gates of the schedules: one turn at a time per linked account or store, and what was
/// tried or failed not tried again at once.</summary>
public sealed class GateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    [Fact]
    public void A_turn_is_one_at_a_time_and_given_back_once_disposed()
    {
        var gate = new YearInReviewGate();
        var account = Guid.NewGuid();

        var turn = gate.TryTake(account);
        Assert.NotNull(turn);
        Assert.True(gate.IsRunning(account));
        Assert.Null(gate.TryTake(account));
        Assert.NotNull(gate.TryTake(Guid.NewGuid()));

        turn.Dispose();
        Assert.False(gate.IsRunning(account));

        // Disposed twice, it does not give back a turn taken since.
        var next = gate.TryTake(account);
        turn.Dispose();
        Assert.True(gate.IsRunning(account));
        next!.Dispose();
    }

    [Fact]
    public void A_try_is_remembered_and_not_made_again_before_its_time()
    {
        var gate = new YearInReviewGate();
        var account = Guid.NewGuid();

        using (var first = gate.TryBegin(account, account, Now, RetryAfter))
        {
            Assert.NotNull(first);
            Assert.Equal(Now, gate.TriedAt(account));

            // Taken: no second turn, and the try is not moved.
            Assert.Null(gate.TryBegin(account, account, Now.AddMinutes(1), RetryAfter));
            Assert.Equal(Now, gate.TriedAt(account));
        }

        // Too soon: refused, and the account is free again.
        Assert.Null(gate.TryBegin(account, account, Now + RetryAfter - TimeSpan.FromTicks(1), RetryAfter));
        Assert.False(gate.IsRunning(account));

        using var later = gate.TryBegin(account, account, Now + RetryAfter, RetryAfter);
        Assert.NotNull(later);
        Assert.Equal(Now + RetryAfter, gate.TriedAt(account));
    }

    [Fact]
    public void A_sync_asked_for_and_the_reading_of_the_day_are_tried_apart_and_forgotten_together()
    {
        var gate = new SyncGate();
        var (account, other) = (Guid.NewGuid(), Guid.NewGuid());
        gate.Tried((account, SyncTrigger.Manual), Now);
        gate.Tried((other, SyncTrigger.Manual), Now);

        using (var turn = gate.TryBegin(account, (account, SyncTrigger.Scheduled), Now, RetryAfter))
        {
            Assert.NotNull(turn);
        }

        gate.ForgetAccount(account);

        Assert.Null(gate.TriedAt((account, SyncTrigger.Manual)));
        Assert.Null(gate.TriedAt((account, SyncTrigger.Scheduled)));
        Assert.Equal(Now, gate.TriedAt((other, SyncTrigger.Manual)));
    }

    [Fact]
    public void A_store_that_failed_is_not_asked_again_before_its_time()
    {
        var gate = new StoreTagGate();

        using (var turn = gate.TryBegin("steam", Now, RetryAfter))
        {
            Assert.NotNull(turn);
            Assert.Null(gate.TryBegin("steam", Now, RetryAfter));
            Assert.NotNull(gate.TryBegin("other", Now, RetryAfter));
            gate.Failed("steam", Now);
        }

        Assert.Null(gate.TryBegin("steam", Now + RetryAfter - TimeSpan.FromTicks(1), RetryAfter));
        using (var turn = gate.TryBegin("steam", Now + RetryAfter, RetryAfter))
        {
            Assert.NotNull(turn);
            gate.Succeeded("steam");
        }

        using var again = gate.TryBegin("steam", Now, RetryAfter);
        Assert.NotNull(again);
    }
}
