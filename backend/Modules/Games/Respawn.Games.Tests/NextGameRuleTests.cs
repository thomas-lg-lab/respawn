namespace Respawn.Games.Tests;

/// <summary>The next games' rules on their own, at their edges: what a game says of the taste
/// (<see cref="NextGames.Affinity"/>), why it is a candidate (<see cref="NextGames.KindOf"/>) and the order
/// (<see cref="NextGames.Rank"/>). What a request makes of them is in <see cref="NextGameTests"/>.</summary>
public sealed class NextGameRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyDictionary<string, string> NoNames = new Dictionary<string, string>();
    private static readonly IReadOnlySet<Guid> NoneAside = new HashSet<Guid>();

    [Fact]
    public void A_game_never_played_says_nothing_of_the_taste_unless_its_owner_said_something_of_it()
    {
        Assert.Equal(0, NextGames.Affinity(Game(), candidate: false));
        Assert.Equal(0, NextGames.Affinity(Game(TimeSpan.Zero), candidate: false));

        Assert.Equal(1.5, NextGames.Affinity(Game(standing: Hand(GameStatus.Finished)), candidate: false));
        Assert.Equal(-1, NextGames.Affinity(Game(standing: Hand(GameStatus.Dropped)), candidate: false));
        Assert.Equal(4, NextGames.Affinity(Game(standing: Favourite()), candidate: false));
    }

    [Fact]
    public void The_hours_count_on_a_logarithm_and_under_an_hour_a_little_against()
    {
        Assert.Equal(-0.3, NextGames.Affinity(Game(TimeSpan.FromMinutes(59)), candidate: false));
        Assert.Equal(Math.Log(2), NextGames.Affinity(Game(TimeSpan.FromHours(1)), candidate: false), 12);
        Assert.Equal(Math.Log(11), NextGames.Affinity(Game(TimeSpan.FromHours(10)), candidate: false), 12);
    }

    [Fact]
    public void Finished_weighs_half_as_much_again_dropped_against_and_a_favourite_three_more()
    {
        var twenty = TimeSpan.FromHours(20);
        Assert.Equal(Math.Log(21) * 1.5, NextGames.Affinity(Game(twenty, standing: Hand(GameStatus.Finished)), candidate: false), 12);
        Assert.Equal(-1, NextGames.Affinity(Game(twenty, standing: Hand(GameStatus.Dropped)), candidate: false));
        Assert.Equal(Math.Log(21) + 3, NextGames.Affinity(Game(twenty, standing: Favourite()), candidate: false), 12);

        // Finished and loved: each in turn.
        var both = Hand(GameStatus.Finished) with { FavouriteSince = Now };
        Assert.Equal(4.5, NextGames.Affinity(Game(TimeSpan.FromMinutes(10), standing: both), candidate: false), 12);

        // A status from the sessions is no word of the owner's.
        var fromPlay = new GameStanding(new StatusSet(GameStatus.Paused, StatusOrigin.Play, Now), null);
        Assert.Equal(Math.Log(21), NextGames.Affinity(Game(twenty, standing: fromPlay), candidate: false), 12);
    }

    [Fact]
    public void A_candidate_never_says_against_itself()
    {
        Assert.Equal(0, NextGames.Affinity(Game(TimeSpan.FromMinutes(20)), candidate: true));
        Assert.Equal(0, NextGames.Affinity(Game(standing: Hand(GameStatus.Dropped)), candidate: true));
        Assert.Equal(Math.Log(11), NextGames.Affinity(Game(TimeSpan.FromHours(10)), candidate: true), 12);
    }

    [Fact]
    public void A_game_never_launched_with_no_status_is_a_new_game_and_one_set_to_play_is_one_whatever_its_time()
    {
        Assert.Equal(NextGameKind.Never, NextGames.KindOf(Game(), setAside: false));
        Assert.Equal(NextGameKind.Never, NextGames.KindOf(Game(TimeSpan.Zero, normally: 36_000), setAside: false));
        Assert.Equal(
            NextGameKind.ToPlay,
            NextGames.KindOf(Game(TimeSpan.FromHours(50), normally: 36_000, standing: Hand(GameStatus.ToPlay)), setAside: false));
    }

    [Fact]
    public void A_paused_game_is_a_candidate_while_played_less_than_its_normal_duration()
    {
        var paused = new GameStanding(new StatusSet(GameStatus.Paused, StatusOrigin.Play, Now), null);
        Assert.Equal(NextGameKind.Paused, NextGames.KindOf(Game(TimeSpan.FromHours(10) - TimeSpan.FromSeconds(1), 36_000, paused), setAside: false));
        Assert.Null(NextGames.KindOf(Game(TimeSpan.FromHours(10), 36_000, paused), setAside: false));
        Assert.Equal(NextGameKind.Paused, NextGames.KindOf(Game(TimeSpan.FromHours(500), standing: paused), setAside: false));

        // Played with no last session its store dates, so no status: paused, under the same rule.
        Assert.Equal(NextGameKind.Paused, NextGames.KindOf(Game(TimeSpan.FromHours(3), 36_000), setAside: false));
        Assert.Null(NextGames.KindOf(Game(TimeSpan.FromHours(10), 36_000), setAside: false));
    }

    [Theory]
    [InlineData(GameStatus.Playing, StatusOrigin.Play)]
    [InlineData(GameStatus.Playing, StatusOrigin.Hand)]
    [InlineData(GameStatus.Finished, StatusOrigin.Hand)]
    [InlineData(GameStatus.Dropped, StatusOrigin.Hand)]
    public void A_game_being_played_finished_or_dropped_is_no_candidate(GameStatus status, StatusOrigin origin)
    {
        var standing = new GameStanding(new StatusSet(status, origin, Now), null);
        Assert.Null(NextGames.KindOf(Game(TimeSpan.FromHours(1), standing: standing), setAside: false));
    }

    [Fact]
    public void A_game_set_aside_endless_or_missing_from_every_store_is_no_candidate()
    {
        Assert.Null(NextGames.KindOf(Game(), setAside: true));
        Assert.Null(NextGames.KindOf(Game(standing: new GameStanding(null, Now)), setAside: false));

        var gone = Game();
        Assert.Null(NextGames.KindOf(gone with { Entries = [Entry(gone.GameId, missing: true)] }, setAside: false));
        Assert.Equal(
            NextGameKind.Never,
            NextGames.KindOf(gone with { Entries = [Entry(gone.GameId, missing: true), Entry(gone.GameId)] }, setAside: false));
    }

    [Fact]
    public void A_library_that_says_nothing_of_a_taste_has_no_candidate()
    {
        var never = Game(name: "Never played");
        var other = Game(name: "Never played either");
        var ranking = NextGames.Rank([never, other], Tags((never, ["steam:1"]), (other, ["steam:2"])), NoNames, NoneAside);
        Assert.Empty(ranking.Games);
    }

    [Fact]
    public void A_played_game_whose_features_every_game_has_says_nothing_rather_than_a_taste_of_no_number()
    {
        // Its vector has no length: made of length one, it once turned the taste NaN.
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var candidate = Game(name: "Candidate");
        var ranking = NextGames.Rank(
            [played, candidate], Tags((played, ["steam:1"]), (candidate, ["steam:1"])), NoNames, NoneAside);
        Assert.Empty(ranking.Games);
    }

    [Fact]
    public void A_candidate_is_scored_by_what_it_shares_with_the_taste_and_one_sharing_nothing_is_left_out()
    {
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var close = Game(name: "Close");
        var closer = Game(name: "Closer");
        var apart = Game(name: "Apart");
        var aside = Game(name: "Aside");
        var ranking = NextGames.Rank(
            [played, close, closer, apart, aside],
            Tags(
                (played, ["steam:a", "steam:b"]),
                (close, ["steam:a", "steam:c"]),
                (closer, ["steam:a", "steam:b"]),
                (apart, ["steam:c"]),
                (aside, ["steam:a", "steam:b"])),
            NoNames,
            new HashSet<Guid> { aside.GameId });

        Assert.Equal(["Closer", "Close"], ranking.Games.Select(game => game.Game.Name));
        Assert.All(ranking.Games, game => Assert.Equal(NextGameKind.Never, game.Kind));
        Assert.Equal(1, ranking.Games[0].Score, 12);

        // Its reason: the features it shares, the heaviest first, and the played games it is close to.
        var reason = ranking.Reasoned(ranking.Games[1]).Reason;
        Assert.Equal(new TasteFeature(TasteFeatureKind.StoreTag, "steam:a"), Assert.Single(reason.Features).Feature);
        Assert.Equal(played.GameId, Assert.Single(reason.Like).GameId);
    }

    [Fact]
    public void A_paused_game_gives_way_to_a_new_one_and_one_set_to_play_gains_a_little()
    {
        // Paused by hand and never played: it says nothing of the taste, which is the played game's alone.
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var paused = Game(normally: 36_000, standing: Hand(GameStatus.Paused), name: "Paused");
        var fresh = Game(name: "Fresh");
        var toPlay = Game(name: "To play", standing: Hand(GameStatus.ToPlay));
        var other = Game(name: "Other");
        var ranking = NextGames.Rank(
            [played, paused, fresh, toPlay, other],
            Tags((played, ["steam:a", "steam:b"]), (paused, ["steam:a"]), (fresh, ["steam:a"]), (toPlay, ["steam:a"]), (other, ["steam:z"])),
            NoNames,
            NoneAside);

        Assert.Equal(["To play", "Fresh", "Paused"], ranking.Games.Select(game => game.Game.Name));
        var scores = ranking.Games.ToDictionary(game => game.Game.Name!, game => game.Score);
        Assert.Equal(scores["Fresh"] * NextGames.PausedFactor, scores["Paused"], 12);
        Assert.Equal(scores["Fresh"] + NextGames.ToPlayBonus, scores["To play"], 12);
    }

    [Fact]
    public void A_paused_game_under_zero_still_gives_way_to_a_new_one()
    {
        // The taste likes a (1.5) and dislikes b (-1); the candidates are made mostly of b, so they score under zero.
        var liked = Game(name: "Liked", standing: Hand(GameStatus.Finished));
        var dropped = Game(TimeSpan.FromHours(10), name: "Dropped", standing: Hand(GameStatus.Dropped));
        var fresh = Game(name: "Fresh");
        var paused = Game(normally: 36_000, standing: Hand(GameStatus.Paused), name: "Paused");
        var tags = Tags((liked, ["steam:a"]), (dropped, ["steam:b"]));
        tags[fresh.GameId] = [new WeightedStoreTag("steam:b", 100, 0), new WeightedStoreTag("steam:a", 50, 1)];
        tags[paused.GameId] = tags[fresh.GameId];
        var ranking = NextGames.Rank([liked, dropped, fresh, paused], tags, NoNames, NoneAside);

        Assert.Equal(["Fresh", "Paused"], ranking.Games.Select(game => game.Game.Name));
        var scores = ranking.Games.ToDictionary(game => game.Game.Name!, game => game.Score);
        Assert.True(scores["Fresh"] < 0);
        Assert.Equal(scores["Fresh"] / NextGames.PausedFactor, scores["Paused"], 12);
    }

    [Fact]
    public void A_candidate_is_scored_against_the_taste_without_its_own_part_which_still_counts_for_the_others()
    {
        // Twenty hours of a paused game made of p: they put p in the taste. A new game made of p is proposed for
        // it; the paused game itself is scored against the rest of the taste, a alone, and shares nothing with it.
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var paused = Game(TimeSpan.FromHours(20), normally: 360_000, standing: Hand(GameStatus.Paused), name: "Paused");
        var fresh = Game(name: "Fresh");
        var ranking = NextGames.Rank(
            [played, paused, fresh],
            Tags((played, ["steam:a"]), (paused, ["steam:p"]), (fresh, ["steam:p"])),
            NoNames,
            NoneAside);

        Assert.Equal(["Fresh"], ranking.Games.Select(game => game.Game.Name));
        Assert.Equal(paused.GameId, Assert.Single(ranking.Reasoned(ranking.Games[0]).Reason.Like).GameId);

        // Made of a as well, it is scored by a alone, the played game's: its own hours add nothing. Two games
        // made of z keep a and p rare enough to weigh (a in 3 games of 5, p in 2).
        var both = Game(TimeSpan.FromHours(20), normally: 360_000, standing: Hand(GameStatus.Paused), name: "Both");
        var twin = Game(name: "Twin");
        var (z1, z2) = (Game(name: "Z1"), Game(name: "Z2"));
        ranking = NextGames.Rank(
            [played, both, twin, z1, z2],
            Tags((played, ["steam:a"]), (both, ["steam:a", "steam:p"]), (twin, ["steam:a", "steam:p"]), (z1, ["steam:z"]), (z2, ["steam:z"])),
            NoNames,
            NoneAside);
        var scores = ranking.Games.ToDictionary(game => game.Game.Name!, game => game.Score);
        var (a, p) = (Math.Log(5.0 / 3), Math.Log(5.0 / 2));
        Assert.Equal(a / Math.Sqrt((a * a) + (p * p)) * NextGames.PausedFactor, scores["Both"], 9);
        Assert.True(scores["Twin"] > scores["Both"]);
    }

    [Fact]
    public void A_game_to_play_and_loved_is_scored_without_its_own_part_and_its_reason_too()
    {
        // Set to play by hand and a favourite, with twenty hours: its affinity is the highest of the library, and
        // none of it counts for itself. Scored by a alone, the played game's, and its reason says a alone: what
        // it gave p is not a reason to propose it.
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var loved = Game(TimeSpan.FromHours(20), standing: Hand(GameStatus.ToPlay) with { FavouriteSince = Now }, name: "Loved");
        var (z1, z2) = (Game(name: "Z1"), Game(name: "Z2"));
        var ranking = NextGames.Rank(
            [played, loved, z1, z2],
            Tags((played, ["steam:a"]), (loved, ["steam:a", "steam:p"]), (z1, ["steam:z"]), (z2, ["steam:z"])),
            NoNames,
            NoneAside);

        var ranked = Assert.Single(ranking.Games, game => game.Game.Name == "Loved");
        Assert.Equal(NextGameKind.ToPlay, ranked.Kind);
        var (a, p) = (Math.Log(4.0 / 2), Math.Log(4.0 / 1));
        Assert.Equal((a / Math.Sqrt((a * a) + (p * p))) + NextGames.ToPlayBonus, ranked.Score, 9);
        var feature = Assert.Single(ranked.Features);
        Assert.Equal(("steam:a", 1.0), (feature.Feature.Key, feature.Share));
    }

    [Fact]
    public void A_game_set_aside_is_counted_only_while_it_would_be_proposed_otherwise()
    {
        // Fresh shares a with the played game: proposed if it were not set aside, so it waits. Paused is made of
        // p, which only it gave the taste: the taste would not propose it, but a wish for p would, so it waits
        // too. Done is finished: it waits for nothing.
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var fresh = Game(name: "Fresh");
        var paused = Game(TimeSpan.FromHours(20), normally: 360_000, standing: Hand(GameStatus.Paused), name: "Paused");
        var done = Game(TimeSpan.FromHours(5), standing: Hand(GameStatus.Finished), name: "Done");
        var other = Game(name: "Other");
        var ranking = NextGames.Rank(
            [played, fresh, paused, done, other],
            Tags((played, ["steam:a"]), (fresh, ["steam:a"]), (paused, ["steam:p"]), (done, ["steam:a"]), (other, ["steam:z"])),
            NoNames,
            new HashSet<Guid> { fresh.GameId, paused.GameId, done.GameId });

        Assert.Empty(ranking.Games);
        Assert.Equal([fresh.GameId, paused.GameId], ranking.SetAside.Select(game => game.GameId));
    }

    [Fact]
    public void A_library_whose_only_game_played_is_a_candidate_proposes_none_rather_than_itself()
    {
        // Twenty hours of a paused game make the whole taste: it is no reason to propose that very game.
        var paused = Game(TimeSpan.FromHours(20), normally: 360_000, standing: Hand(GameStatus.Paused), name: "Paused");
        var other = Game(name: "Other");
        var ranking = NextGames.Rank([paused, other], Tags((paused, ["steam:p"]), (other, ["steam:z"])), NoNames, NoneAside);

        Assert.Empty(ranking.Games);
    }

    [Fact]
    public void The_first_proposals_each_lead_with_another_feature_before_the_score_orders_the_rest()
    {
        // The taste is mostly a, a little b: Alpha and Beta, made of a, score above Gamma, made of b.
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var alpha = Game(name: "Alpha");
        var beta = Game(name: "Beta");
        var gamma = Game(name: "Gamma");
        var tags = Tags((alpha, ["steam:a"]), (beta, ["steam:a"]), (gamma, ["steam:b"]));
        tags[played.GameId] = [new WeightedStoreTag("steam:a", 100, 0), new WeightedStoreTag("steam:b", 20, 1)];
        var ranking = NextGames.Rank([played, alpha, beta, gamma], tags, NoNames, NoneAside);

        // Beta leads with a, already Alpha's lead: Gamma, leading with b, takes its turn.
        Assert.Equal(["Alpha", "Gamma", "Beta"], ranking.Games.Select(game => game.Game.Name));
        Assert.True(ranking.Games[1].Score < ranking.Games[2].Score);
    }

    [Fact]
    public void A_game_outside_the_library_is_weighed_against_its_taste_and_puts_nothing_in_it()
    {
        // The taste is the finished game's, a and b; the other game of the library makes a and b rare.
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var other = Game(name: "Other");
        var ranking = NextGames.Rank([played, other], Tags((played, ["steam:a", "steam:b"]), (other, ["steam:c"])), NoNames, NoneAside);

        var same = ranking.Outside(Guid.NewGuid(), [], [], Weighted("steam:a", "steam:b"), null);
        Assert.Equal(1, same.Taste!.Value, 12);
        Assert.Equal(played.GameId, Assert.Single(same.Like).GameId);
        Assert.Equal(2, same.Features.Count);

        // A feature no game of the library has is as rare as one only one game has: half of it is the taste's.
        var half = ranking.Outside(Guid.NewGuid(), [], [], Weighted("steam:a", "steam:z"), null);
        Assert.Equal(0.5, half.Taste!.Value, 12);
        Assert.Equal(new TasteFeature(TasteFeatureKind.StoreTag, "steam:a"), Assert.Single(half.Features).Feature);

        // Nothing in common with the taste: no score and no reason, and no answer without a wish.
        var apart = ranking.Outside(Guid.NewGuid(), [], [], Weighted("steam:c"), null);
        Assert.Null(apart.Taste);
        Assert.Empty(apart.Features);
        Assert.Empty(apart.Like);
        Assert.Null(apart.Answer);

        // Weighing it proposes nothing more of the library: its other game shares nothing with the taste.
        Assert.Empty(ranking.Games);
    }

    [Fact]
    public void A_game_outside_the_library_answers_a_wish_by_what_it_is_made_of_whatever_the_taste()
    {
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var ranking = NextGames.Rank([played], Tags((played, ["steam:a"])), NoNames, NoneAside);
        var wish = Wishes.Read("automation", new Dictionary<string, string> { ["steam:9"] = "Automation" }, [], []);

        var answers = ranking.Outside(Guid.NewGuid(), [], [], Weighted("steam:9"), wish);
        Assert.NotNull(answers.Answer);
        Assert.Null(answers.Taste);
        Assert.Equal(new TasteFeature(TasteFeatureKind.StoreTag, "steam:9"), Assert.Single(answers.Features).Feature);

        Assert.Null(ranking.Outside(Guid.NewGuid(), [], [], Weighted("steam:a"), wish).Answer);

        // A genre of the game database named like a tag is that tag.
        var other = Game(name: "Other");
        var named = NextGames.Rank(
            [played, other], Tags((played, ["steam:9"]), (other, ["steam:c"])), new Dictionary<string, string> { ["steam:9"] = "Automation" }, NoneAside);
        Assert.Equal(1, named.Outside(Guid.NewGuid(), ["Automation"], [], [], null).Taste!.Value, 12);
    }

    [Fact]
    public void A_wished_game_the_library_owns_is_weighed_against_the_taste_without_its_own_part()
    {
        var owned = Game(TimeSpan.FromHours(100), name: "Owned");
        var close = Game(TimeSpan.FromHours(10), name: "Close", standing: Hand(GameStatus.Finished));
        var other = Game(name: "Other");
        var library = Tags((owned, ["steam:a", "steam:b"]), (close, ["steam:b"]), (other, ["steam:c"]));

        // Alone in the taste, it is close to nothing but itself.
        var alone = NextGames.Rank([owned, other], library, NoNames, NoneAside);
        Assert.Null(alone.Outside(owned.GameId, [], [], Weighted("steam:a", "steam:b"), null).Taste);

        // Beside another, what it is close to is the other: the same as a game of the same tags with no hours.
        var ranking = NextGames.Rank([owned, close, other], library, NoNames, NoneAside);
        var weighed = ranking.Outside(owned.GameId, [], [], Weighted("steam:a", "steam:b"), null);
        Assert.Equal(new TasteFeature(TasteFeatureKind.StoreTag, "steam:b"), Assert.Single(weighed.Features).Feature);
        Assert.Equal(close.GameId, Assert.Single(weighed.Like).GameId);
        Assert.True(weighed.Taste < ranking.Outside(Guid.NewGuid(), [], [], Weighted("steam:a", "steam:b"), null).Taste);
    }

    [Fact]
    public void The_games_never_launched_close_to_a_wished_one_are_given_the_closest_first_three_at_most()
    {
        string[] made = ["steam:a", "steam:b", "steam:c", "steam:d", "steam:e", "steam:f"];
        var same = Game(name: "Same", normally: 36_000) with { CoverSource = "igdb" };
        var near = Game(name: "Near");
        var toPlay = Game(name: "To play", standing: Hand(GameStatus.ToPlay));
        var fourth = Game(name: "Fourth");
        var half = Game(name: "Half");
        var few = Game(name: "Few");
        var played = Game(TimeSpan.FromHours(10), name: "Played");
        var retried = Game(TimeSpan.FromHours(1), name: "Launched, to play again", standing: Hand(GameStatus.ToPlay));
        var finished = Game(name: "Finished elsewhere", standing: Hand(GameStatus.Finished));
        var aside = Game(name: "Set aside");
        // Games made of something else, as most of a library is: without them no tag here would be rare.
        var others = Enumerable.Range(0, 60).Select(rank => (Game: Game(name: "Other"), Keys: new[] { $"steam:other-{rank}" })).ToArray();
        var ranking = NextGames.Rank(
            [.. others.Select(other => other.Game), few, half, fourth, toPlay, near, same, played, retried, finished, aside],
            Tags([
                (same, made),
                (near, [.. made, "steam:g"]),
                (toPlay, [.. made, "steam:g", "steam:h"]),
                (fourth, [.. made, "steam:g", "steam:h", "steam:i"]),
                (half, [.. made[..5], "steam:p", "steam:q", "steam:r", "steam:s", "steam:t", "steam:u"]),
                (few, made[..4]),
                (played, made),
                (retried, made),
                (finished, made),
                (aside, made),
                .. others]),
            NoNames,
            new HashSet<Guid> { aside.GameId });

        var unplayed = ranking.Unplayed(Guid.NewGuid(), [], [], Weighted(made));
        Assert.Equal(["Same", "Near", "To play"], unplayed.Select(game => game.Name));
        Assert.Equal((36_000, "igdb"), (unplayed[0].NormallySeconds, unplayed[0].CoverSource));
        Assert.Null(unplayed[1].CoverSource);

        // Owned too, it is not close to itself.
        Assert.Equal(["Near", "To play", "Fourth"], ranking.Unplayed(same.GameId, [], [], Weighted(made)).Select(game => game.Name));
    }

    [Fact]
    public void A_likeness_too_weak_or_of_too_few_features_gives_no_unplayed_game()
    {
        string[] made = ["steam:a", "steam:b", "steam:c", "steam:d", "steam:e"];
        var apart = Game(name: "Apart");
        var few = Game(name: "Few");
        var other = Game(name: "Other");
        var ranking = NextGames.Rank(
            [apart, few, other],
            Tags((apart, [.. made, "steam:p", "steam:q", "steam:r", "steam:s", "steam:t", "steam:u"]), (few, ["steam:v", "steam:w"]), (other, ["steam:z"])),
            NoNames,
            NoneAside);

        // Five features shared, among many each game has alone.
        Assert.Empty(ranking.Unplayed(Guid.NewGuid(), [], [], Weighted([.. made, "steam:1", "steam:2", "steam:3", "steam:4", "steam:5", "steam:6"])));

        // The same features, but two: alike by all that is known of them, which is too little.
        Assert.Empty(ranking.Unplayed(Guid.NewGuid(), [], [], Weighted("steam:v", "steam:w")));
        Assert.Empty(ranking.Unplayed(Guid.NewGuid(), [], [], []));
    }

    [Fact]
    public void A_genre_named_like_a_tag_only_wished_games_carry_answers_a_wish_for_that_tag()
    {
        var played = Game(TimeSpan.FromHours(10), name: "Played", standing: Hand(GameStatus.Finished));
        var ranking = NextGames.Rank([played], Tags((played, ["steam:a"])), NoNames, NoneAside);
        var names = new Dictionary<string, string> { ["steam:9"] = "Automation" };
        var wish = Wishes.Read("automation", names, ["Automation"], []);

        Assert.NotNull(ranking.Outside(Guid.NewGuid(), ["Automation"], [], [], wish, NextGames.Named(names.Keys, names)).Answer);
    }

    private static OwnedGame Game(TimeSpan? playtime = null, int? normally = null, GameStanding? standing = null, string? name = "A game")
    {
        var id = Guid.NewGuid();
        return new OwnedGame(id, name, playtime, null, null, [Entry(id)], NormallySeconds: normally, Standing: standing);
    }

    private static OwnedEntry Entry(Guid game, bool missing = false) =>
        new(game, null, Guid.NewGuid(), Guid.NewGuid(), "steam", "1", null, null, null, Now, Now, missing ? Now : null);

    private static GameStanding Hand(GameStatus status) => new(new StatusSet(status, StatusOrigin.Hand, Now), null);

    private static GameStanding Favourite() => GameStanding.None with { FavouriteSince = Now };

    /// <summary>Each game's tags, as heavy as one another, in the order given.</summary>
    private static Dictionary<Guid, IReadOnlyList<WeightedStoreTag>> Tags(params (OwnedGame Game, string[] Keys)[] games) =>
        games.ToDictionary(
            item => item.Game.GameId,
            item => (IReadOnlyList<WeightedStoreTag>)[.. item.Keys.Select((key, rank) => new WeightedStoreTag(key, 100, rank))]);

    /// <summary>A game's tags as heavy as one another, in the order given.</summary>
    private static IReadOnlyList<WeightedStoreTag> Weighted(params string[] keys) =>
        [.. keys.Select((key, rank) => new WeightedStoreTag(key, 100, rank))];
}
