namespace Respawn.Games.Tests;

/// <summary>Searching the backlog by what one feels like playing, the rules on their own: how words are read
/// (<see cref="Wishes.Read"/>), how well a game answers (<see cref="Wishes.Match"/>) and the order of the games
/// that do (<see cref="NextGamesRanking.Answering"/>). What a request makes of them is in
/// <see cref="NextGameTests"/>.</summary>
public sealed class WishRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlySet<Guid> NoneAside = new HashSet<Guid>();

    private static readonly Dictionary<string, string> TagNames = new()
    {
        ["steam:1"] = "Co-op",
        ["steam:2"] = "Online Co-Op",
        ["steam:3"] = "Relaxing",
        ["steam:4"] = "Souls-like",
        ["steam:5"] = "Horror",
        ["steam:6"] = "Puzzle",
        ["steam:7"] = "Short",
        ["steam:8"] = "Open World",
        ["steam:9"] = "Automation",
    };

    private static TasteFeature Tag(string key) => new(TasteFeatureKind.StoreTag, key);

    private static Wish Read(string text, string[]? genres = null, string[]? themes = null) =>
        Wishes.Read(text, TagNames, genres ?? [], themes ?? []);

    [Fact]
    public void The_library_s_names_are_read_whatever_their_case_accents_plural_or_hyphens()
    {
        var wish = Read("PUZZLES, souls like et open-world");
        Assert.Equal(["PUZZLES", "souls like", "open world"], wish.Understood.Select(term => term.Words));
        Assert.Equal([[Tag("steam:6")], [Tag("steam:4")], [Tag("steam:8")]], wish.Understood.Select(term => term.Features));
        Assert.Empty(wish.Unknown);
    }

    [Fact]
    public void Everyday_words_in_french_and_english_name_what_the_library_has_of_them()
    {
        var coop = Assert.Single(Read("un jeu en coop").Understood);
        Assert.Equal("coop", coop.Words);
        Assert.Equal([Tag("steam:1"), Tag("steam:2")], coop.Features);

        Assert.Equal([Tag("steam:3")], Assert.Single(Read("quelque chose de détente").Understood).Features);
        Assert.Equal([Tag("steam:3")], Assert.Single(Read("cosy").Understood).Features);
        Assert.Equal([Tag("steam:5")], Assert.Single(Read("j'ai envie d'horreur").Understood).Features);
        Assert.Equal([Tag("steam:1"), Tag("steam:2")], Assert.Single(Read("à plusieurs").Understood).Features);
        Assert.Equal([Tag("steam:9")], Assert.Single(Read("un jeu de factory").Understood).Features);
        Assert.Equal([Tag("steam:9")], Assert.Single(Read("une usine").Understood).Features);

        // Understood, though the library has nothing of it: answered by no game.
        var racing = Assert.Single(Read("course").Understood);
        Assert.Empty(racing.Features);
        Assert.Null(racing.Length);
    }

    [Fact]
    public void A_length_is_said_in_everyday_words_before_a_tag_of_the_same_name()
    {
        var wish = Read("short horror, une soirée");
        Assert.Equal([GameLength.Short], wish.Lengths);
        Assert.Equal([Tag("steam:5")], Assert.Single(wish.Asked).Features);
        Assert.Equal(["short", "horror"], wish.Understood.Select(term => term.Words));
        Assert.Equal([GameLength.Medium, GameLength.Long], Read("long ou moyen").Lengths.Order());
    }

    [Fact]
    public void The_game_database_s_names_are_read_whole_by_each_side_and_by_what_their_brackets_hold()
    {
        string[] genres = ["Role-playing (RPG)", "Hack and slash/Beat 'em up"];
        string[] themes = ["Open world", "Science fiction"];
        Assert.Equal([new TasteFeature(TasteFeatureKind.Genre, "Role-playing (RPG)")], Assert.Single(Read("role playing", genres).Understood).Features);
        Assert.Equal([new TasteFeature(TasteFeatureKind.Genre, "Hack and slash/Beat 'em up")], Assert.Single(Read("hack and slash", genres).Understood).Features);
        Assert.Equal([new TasteFeature(TasteFeatureKind.Theme, "Science fiction")], Assert.Single(Read("science-fiction", themes: themes).Understood).Features);

        // Named like a tag of the library, it is that tag, as in the taste.
        Assert.Equal([Tag("steam:8")], Assert.Single(Read("open world", themes: themes).Understood).Features);
    }

    [Fact]
    public void Words_that_say_nothing_are_left_and_words_not_known_are_given_back_once_as_written()
    {
        var wish = Read("I want something with Zorglub, zorglub et du puzzle");
        Assert.Equal(["Zorglub"], wish.Unknown);
        Assert.Equal([Tag("steam:6")], Assert.Single(wish.Understood).Features);

        Assert.Empty(Read("   ").Understood);
        Assert.Empty(Read("un jeu").Unknown);
    }

    [Fact]
    public void The_same_thing_asked_twice_or_in_two_languages_is_one_term()
    {
        var wish = Read("horror horreur coop co-op court short");
        Assert.Equal(["horror", "coop", "court"], wish.Understood.Select(term => term.Words));
    }

    [Fact]
    public void The_same_words_said_twice_are_one_term_even_of_nothing_the_library_has()
    {
        var wish = Read("horror course course");
        Assert.Equal(["horror", "course"], wish.Understood.Select(term => term.Words));
        Assert.Equal(2, wish.Asked.Count);
    }

    [Fact]
    public void A_genre_named_close_to_a_tag_but_not_like_it_stays_a_genre_beside_the_tag()
    {
        var tags = new Dictionary<string, string> { ["steam:9"] = "Sports", ["steam:10"] = "Turn-Based Strategy" };
        string[] genres = ["Sport", "Turn-based strategy (TBS)"];

        Assert.Equal(
            [Tag("steam:9"), new TasteFeature(TasteFeatureKind.Genre, "Sport")],
            Assert.Single(Wishes.Read("sport", tags, genres, []).Understood).Features);
        Assert.Equal(
            [Tag("steam:10"), new TasteFeature(TasteFeatureKind.Genre, "Turn-based strategy (TBS)")],
            Assert.Single(Wishes.Read("turn based strategy", tags, genres, []).Understood).Features);
    }

    [Fact]
    public void An_everyday_word_that_is_also_a_tag_of_the_library_keeps_that_tag()
    {
        var tags = new Dictionary<string, string> { ["steam:11"] = "Combat", ["steam:12"] = "Fighting" };
        var combat = Assert.Single(Wishes.Read("combat", tags, [], []).Understood);
        Assert.Equal([Tag("steam:12"), Tag("steam:11")], combat.Features);
    }

    [Fact]
    public void A_wish_longer_than_its_limit_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Read(new string('a', Wishes.MostCharacters + 1)));
        Assert.Empty(Read(new string('a', Wishes.MostCharacters)).Understood);
    }

    [Fact]
    public void A_game_answers_each_term_by_its_strongest_feature_averaged_over_the_terms()
    {
        var wish = Read("coop horror");
        var strengths = new Dictionary<TasteFeature, double> { [Tag("steam:2")] = 0.5, [Tag("steam:1")] = 0.8, [Tag("steam:6")] = 1 };
        Assert.Equal(0.4, Wishes.Match(strengths, wish, out var answers), 12);
        Assert.Equal(Tag("steam:1"), Assert.Single(answers).Feature);
        Assert.Equal(1, answers[0].Share);

        strengths[Tag("steam:5")] = 0.6;
        Assert.Equal(0.7, Wishes.Match(strengths, wish, out answers), 12);
        Assert.Equal([Tag("steam:1"), Tag("steam:5")], answers.Select(answer => answer.Feature));
        Assert.Equal(1, answers.Sum(answer => answer.Share), 12);

        // A feature that answers two terms answers both in full.
        var tactics = new Dictionary<string, string> { ["steam:10"] = "Turn-Based Strategy", ["steam:13"] = "Strategy" };
        var strategy = Wishes.Read("strategie tour par tour", tactics, [], []);
        Assert.Equal(2, strategy.Asked.Count);
        Assert.Equal(1, Wishes.Match(new Dictionary<TasteFeature, double> { [Tag("steam:10")] = 1 }, strategy, out answers), 12);
        Assert.Equal(1, Assert.Single(answers).Share, 12);

        // A wish of a length alone is answered by every game, and one of nothing the library has by none.
        Assert.Equal(1, Wishes.Match(strengths, Read("court"), out answers));
        Assert.Empty(answers);
        Assert.Equal(0, Wishes.Match(strengths, Read("course"), out _));
    }

    [Fact]
    public void The_games_that_answer_come_by_how_well_then_by_the_taste_and_the_taste_need_not_propose_them()
    {
        var played = Game("Played", TimeSpan.FromHours(20), standing: Hand(GameStatus.Finished));
        var close = Game("Coop Close");
        var far = Game("Coop Far");
        var horror = Game("Horror Unproposed");
        var half = Game("Coop Half");
        var aside = Game("Coop Aside");
        var none = Game("Nothing Asked");
        OwnedGame[] games = [played, close, far, horror, half, aside, none];
        var tags = Tags(
            (played, [("steam:6", 100)]),
            (close, [("steam:1", 100), ("steam:6", 100)]),
            (far, [("steam:1", 100)]),
            (horror, [("steam:5", 100)]),
            (half, [("steam:8", 100), ("steam:1", 50)]),
            (aside, [("steam:1", 100)]),
            (none, [("steam:3", 100)]));
        var ranking = NextGames.Rank(games, tags, TagNames, new HashSet<Guid> { aside.GameId });

        // The taste is puzzles: horror shares nothing with it and is not proposed, but a wish finds it.
        Assert.DoesNotContain(ranking.Games, ranked => ranked.Game == horror);
        Assert.Equal(["Horror Unproposed"], ranking.Answering(Read("horreur")).Select(ranked => ranked.Game.Name));

        var coop = ranking.Answering(Read("coop"));
        Assert.Equal(["Coop Close", "Coop Far", "Coop Half"], coop.Select(ranked => ranked.Game.Name));
        Assert.Equal(1 + (Wishes.TasteWeight * ranking.Games.Single(ranked => ranked.Game == close).Score), coop[0].Score, 12);
        Assert.Equal(1, coop[1].Score, 12);
        Assert.Equal(0.5, coop[2].Score, 12);
        Assert.Equal(Tag("steam:1"), Assert.Single(coop[0].Features).Feature);

        // Its reason says what answered and the games played close to it, as a proposal's does.
        var reasoned = ranking.Reasoned(coop[0]);
        Assert.Equal(played.GameId, Assert.Single(reasoned.Reason.Like).GameId);

        // Set aside, a game only a wish finds waits like the taste's, to be put back.
        var setAside = NextGames.Rank(games, tags, TagNames, new HashSet<Guid> { aside.GameId, horror.GameId });
        Assert.Equal(new HashSet<Guid> { horror.GameId, aside.GameId }, setAside.SetAside.Select(game => game.GameId).ToHashSet());
        Assert.Empty(setAside.Answering(Read("horreur")));

        // A length alone keeps the proposals as they are.
        Assert.Equal(ranking.Games, ranking.Answering(Read("court")));
    }

    [Fact]
    public void A_library_that_says_nothing_of_a_taste_still_answers_a_wish()
    {
        var first = Game("Coop New");
        var second = Game("Puzzle New");
        var ranking = NextGames.Rank([first, second], Tags((first, [("steam:1", 100)]), (second, [("steam:6", 100)])), TagNames, NoneAside);
        Assert.Empty(ranking.Games);
        var found = Assert.Single(ranking.Answering(Read("coop")));
        Assert.Equal(first, found.Game);
        Assert.Empty(ranking.Reasoned(found).Reason.Like);
    }

    private static OwnedGame Game(string name, TimeSpan? playtime = null, GameStanding? standing = null)
    {
        var id = Guid.NewGuid();
        var entry = new OwnedEntry(id, null, Guid.NewGuid(), Guid.NewGuid(), "steam", "1", null, null, null, Now, Now, null);
        return new OwnedGame(id, name, playtime, null, null, [entry], Standing: standing);
    }

    private static GameStanding Hand(GameStatus status) => new(new StatusSet(status, StatusOrigin.Hand, Now), null);

    private static Dictionary<Guid, IReadOnlyList<WeightedStoreTag>> Tags(params (OwnedGame Game, (string Key, int Weight)[] Tags)[] games) =>
        games.ToDictionary(
            item => item.Game.GameId,
            item => (IReadOnlyList<WeightedStoreTag>)[.. item.Tags.Select((tag, rank) => new WeightedStoreTag(tag.Key, tag.Weight, rank))]);
}
