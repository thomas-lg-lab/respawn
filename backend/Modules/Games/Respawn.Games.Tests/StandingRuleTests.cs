namespace Respawn.Games.Tests;

/// <summary>The rules worked out at each read, on their own, at their edges: the status a game's sessions give
/// it (<see cref="StatusFromPlay"/>) and the games that may be finished (<see cref="MaybeFinished"/>). What a
/// request makes of them is in <see cref="StatusTests"/> and <see cref="MaybeFinishedTests"/>.</summary>
public sealed class StandingRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_game_is_playing_until_its_last_session_is_thirty_days_old_then_paused_from_that_day()
    {
        var almost = Now - StatusFromPlay.PausedAfter + TimeSpan.FromSeconds(1);
        Assert.Equal(
            new StatusSet(GameStatus.Playing, StatusOrigin.Play, almost),
            StatusFromPlay.Follow(GameStanding.None, almost, Now).Status);

        var last = Now - StatusFromPlay.PausedAfter;
        Assert.Equal(
            new StatusSet(GameStatus.Paused, StatusOrigin.Play, Now),
            StatusFromPlay.Follow(GameStanding.None, last, Now).Status);
    }

    [Fact]
    public void Sessions_change_nothing_of_a_status_set_by_hand_nor_of_a_game_with_no_last_session()
    {
        var said = new GameStanding(new StatusSet(GameStatus.ToPlay, StatusOrigin.Hand, Now.AddDays(-90)), null);
        Assert.Same(said, StatusFromPlay.Follow(said, Now.AddHours(-1), Now));

        var favourite = GameStanding.None with { FavouriteSince = Now };
        Assert.Same(favourite, StatusFromPlay.Follow(favourite, null, Now));
    }

    [Theory]
    [InlineData(null, 10)]
    [InlineData(0, 10)]
    [InlineData(36_000, null)]
    public void A_game_with_no_normal_duration_or_no_time_is_never_offered(int? normally, int? hours)
    {
        Assert.False(MaybeFinished.Offers(Game(hours is { } value ? TimeSpan.FromHours(value) : null, normally)));
    }

    [Fact]
    public void A_game_is_offered_from_the_second_it_reaches_its_normal_duration()
    {
        Assert.False(MaybeFinished.Offers(Game(TimeSpan.FromHours(10) - TimeSpan.FromSeconds(1), 36_000)));
        Assert.True(MaybeFinished.Offers(Game(TimeSpan.FromHours(10), 36_000)));
    }

    [Theory]
    [InlineData(GameStatus.Finished, StatusOrigin.Hand, false)]
    [InlineData(GameStatus.Dropped, StatusOrigin.Hand, false)]
    [InlineData(GameStatus.Paused, StatusOrigin.Hand, true)]
    [InlineData(GameStatus.ToPlay, StatusOrigin.Hand, true)]
    [InlineData(GameStatus.Playing, StatusOrigin.Play, true)]
    [InlineData(GameStatus.Paused, StatusOrigin.Play, true)]
    public void Only_finished_or_dropped_by_hand_keeps_a_game_played_long_enough_from_being_offered(
        GameStatus status, StatusOrigin origin, bool offered)
    {
        var standing = new GameStanding(new StatusSet(status, origin, Now), null);
        Assert.Equal(offered, MaybeFinished.Offers(Game(TimeSpan.FromHours(20), 36_000, standing)));
    }

    [Fact]
    public void A_game_said_to_have_no_end_is_never_offered()
    {
        Assert.False(MaybeFinished.Offers(Game(TimeSpan.FromHours(20), 36_000, new GameStanding(null, Now))));
    }

    [Fact]
    public void A_game_answered_not_finished_comes_back_once_played_half_as_long_again_or_when_it_lost_time()
    {
        var standing = GameStanding.None with { NotFinished = new NotFinishedAnswer(TimeSpan.FromHours(10), Now) };

        // A game that normally takes 8 hours, answered at 10.
        const int normally = 8 * 3600;
        Assert.False(MaybeFinished.Offers(Game(TimeSpan.FromHours(10), normally, standing)));
        Assert.False(MaybeFinished.Offers(Game(TimeSpan.FromHours(15) - TimeSpan.FromSeconds(1), normally, standing)));
        Assert.True(MaybeFinished.Offers(Game(TimeSpan.FromHours(15), normally, standing)));

        // Less than at the answer (an account unlinked since): the answer no longer holds, the duration still does.
        Assert.True(MaybeFinished.Offers(Game(TimeSpan.FromHours(10) - TimeSpan.FromSeconds(1), normally, standing)));
        Assert.False(MaybeFinished.Offers(Game(TimeSpan.FromHours(8) - TimeSpan.FromSeconds(1), normally, standing)));
    }

    private static OwnedGame Game(TimeSpan? playtime, int? normallySeconds, GameStanding? standing = null) =>
        new(Guid.NewGuid(), "A game", playtime, null, null, [], NormallySeconds: normallySeconds, Standing: standing);
}
