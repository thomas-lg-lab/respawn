using Respawn.Games.Services;

namespace Respawn.Games;

/// <summary>What a game is made of, for the taste: a tag its store's players gave it, or a genre or a theme the
/// game database gives it.</summary>
public enum TasteFeatureKind
{
    /// <summary>A store's tag, by its key (<see cref="StoreTagKeys"/>).</summary>
    StoreTag,

    /// <summary>A genre, in the game database's words (<see cref="GameFacts.Genres"/>).</summary>
    Genre,

    /// <summary>A theme, likewise (<see cref="GameFacts.Themes"/>).</summary>
    Theme,
}

/// <summary>One thing a game is made of: a store's tag by its key, or a genre or a theme by its words. A store's
/// tag and a genre or a theme of the same name (Steam's "Open World", IGDB's "Open world") are one feature, said
/// as the tag.</summary>
public sealed record TasteFeature(TasteFeatureKind Kind, string Key);

/// <summary>A tag a store's players gave a game, with its weight and its place among the game's tags.</summary>
/// <param name="Key">The store and the tag's id in it (<see cref="StoreTagKeys"/>).</param>
/// <param name="Weight">How much the store weighs it on the game: what it means is its share of the game's
/// heaviest tag.</param>
/// <param name="Rank">Its place among the game's tags, the heaviest at 0.</param>
public sealed record WeightedStoreTag(string Key, int Weight, int Rank);

/// <summary>The tags of some games, read once, in the two shapes the next games need.</summary>
/// <param name="Shown">The tags each game shows, as keys, each once, the heaviest on its entry first.</param>
/// <param name="Weighted">The tags of one store entry of each game, with their weight and place: what the
/// taste is made of.</param>
public sealed record GameStoreTags(
    IReadOnlyDictionary<Guid, IReadOnlyList<string>> Shown, IReadOnlyDictionary<Guid, IReadOnlyList<WeightedStoreTag>> Weighted);

/// <summary>Why a game is proposed: what it shares with the taste that weighs most in its score, and the games
/// played closest to it that weigh most in the taste. Data, never a sentence: the front says it.</summary>
/// <param name="Features">At most <see cref="NextGames.ReasonFeatures"/>, the heaviest first.</param>
/// <param name="Like">At most <see cref="NextGames.ReasonGames"/>, the closest first.</param>
public sealed record NextGameReason(IReadOnlyList<ReasonFeature> Features, IReadOnlyList<LikeGame> Like);

/// <summary>A feature of a reason, and its share of the game's score, between 0 and 1.</summary>
public sealed record ReasonFeature(TasteFeature Feature, double Share);

/// <summary>A game played that a proposal is close to, with the time it was played.</summary>
public sealed record LikeGame(Guid GameId, string? Name, TimeSpan? Playtime);

/// <summary>Why a game is a candidate.</summary>
public enum NextGameKind
{
    /// <summary>Never launched, and no status set.</summary>
    Never,

    /// <summary>Set "to play" by hand, launched or not.</summary>
    ToPlay,

    /// <summary>Paused, by hand or from its sessions, or played with no last session a store dates, and played
    /// less than its normal duration (or it has none).</summary>
    Paused,
}

/// <summary>A game proposed to play next, as in the library, with its score and why.</summary>
/// <param name="Score">The cosine between the game and the taste without its own part, with the touches of <see cref="NextGames"/>:
/// only the order means something.</param>
public sealed record NextGame(OwnedGame Game, NextGameKind Kind, double Score, NextGameReason Reason);

/// <summary>Which proposals to keep, the order left as it is. An empty set keeps every one.</summary>
/// <param name="Lengths">The games of these lengths (<see cref="GameLengths"/>).</param>
/// <param name="Kinds">The games proposed for these reasons.</param>
public sealed record NextGamesFilter(IReadOnlySet<GameLength> Lengths, IReadOnlySet<NextGameKind> Kinds)
{
    public bool Keeps(RankedGame ranked) =>
        (Lengths.Count == 0 || Lengths.Contains(GameLengths.Of(ranked.Game.NormallySeconds)))
        && (Kinds.Count == 0 || Kinds.Contains(ranked.Kind));
}

/// <summary>A candidate at its place among the next games, before the games it is close to are looked for.</summary>
/// <param name="Features">What it shares with the taste that weighs most in its score
/// (<see cref="NextGameReason.Features"/>).</param>
public sealed record RankedGame(OwnedGame Game, NextGameKind Kind, double Score, IReadOnlyList<ReasonFeature> Features);

/// <summary>A game outside the library weighed against its taste (<see cref="NextGamesRanking.Outside"/>): a wished
/// game.</summary>
/// <param name="Taste">How close it is to the taste, about 0 to 1, as the next games' score; null when the taste
/// shares nothing with it, or the library says nothing of a taste.</param>
/// <param name="Features">What it shares with the taste that weighs most, or what answered a wish, the heaviest
/// first.</param>
/// <param name="Like">The played games closest to it that weigh most in the taste.</param>
/// <param name="Answer">How well it answers a wish (<see cref="Wishes.Match"/>) plus the taste weighed by
/// <see cref="Wishes.TasteWeight"/>; null without a wish, or when it does not answer it.</param>
public sealed record OutsideGame(double? Taste, IReadOnlyList<ReasonFeature> Features, IReadOnlyList<LikeGame> Like, double? Answer);

/// <summary>A game of the library never launched that is close to a game outside it
/// (<see cref="NextGamesRanking.Unplayed"/>).</summary>
/// <param name="CoverSource">The source of the cover its owner chose; null while they chose none.</param>
/// <param name="NormallySeconds">How long it takes at a normal pace; null when nobody said.</param>
public sealed record UnplayedGame(Guid GameId, string? Name, string? CoverSource, int? NormallySeconds);

/// <summary>An owner's taste, as the next games weigh it, to weigh games outside the library by
/// (<see cref="NextGamesRanking.Outside"/>), with what a wish may be read with.</summary>
/// <param name="Ranking">The library's ranking, which holds the taste.</param>
/// <param name="TagNames">The English name of every tag of the instance, by key.</param>
/// <param name="LibraryTags">The keys of the tags the library's games carry.</param>
/// <param name="Genres">The genres of the library's games, as the game database says them.</param>
/// <param name="Themes">Their themes, likewise.</param>
public sealed record OwnerTaste(
    NextGamesRanking Ranking,
    IReadOnlyDictionary<string, string> TagNames,
    IReadOnlySet<string> LibraryTags,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Themes);

/// <summary>A library's candidates in order (<see cref="NextGames.Rank"/>), and what gives the reason of
/// any of them. The order costs one look at each game; the played games a proposal is close to cost one look at
/// every game played for each proposal, so they are worked out for the proposals shown and no other.</summary>
public sealed class NextGamesRanking
{
    private readonly IReadOnlyDictionary<Guid, Dictionary<TasteFeature, double>> _vectors;
    private readonly IReadOnlyDictionary<Guid, double> _lengths;
    private readonly IReadOnlyDictionary<Guid, double> _affinities;
    private readonly IReadOnlyDictionary<Guid, OwnedGame> _byId;
    private readonly IReadOnlyList<Guid> _liked;
    private readonly IReadOnlyList<(OwnedGame Game, NextGameKind Kind)> _candidates;
    private readonly IReadOnlyDictionary<Guid, Dictionary<TasteFeature, double>> _strengths;
    private readonly IReadOnlyDictionary<TasteFeature, double> _taste;
    private readonly double _tasteSquare;
    private readonly IReadOnlyDictionary<TasteFeature, double> _rarity;
    private readonly double _unseenRarity;
    private readonly IReadOnlyDictionary<string, TasteFeature> _named;

    internal NextGamesRanking(
        IReadOnlyList<RankedGame> games,
        IReadOnlyList<OwnedGame> setAside,
        IReadOnlyDictionary<Guid, Dictionary<TasteFeature, double>> vectors,
        IReadOnlyDictionary<Guid, double> lengths,
        IReadOnlyDictionary<Guid, double> affinities,
        IReadOnlyDictionary<Guid, OwnedGame> byId,
        IReadOnlyList<Guid> liked,
        IReadOnlyList<(OwnedGame Game, NextGameKind Kind)> candidates,
        IReadOnlyDictionary<Guid, Dictionary<TasteFeature, double>> strengths,
        IReadOnlyDictionary<TasteFeature, double> taste,
        (IReadOnlyDictionary<TasteFeature, double> Rarity, double Unseen, IReadOnlyDictionary<string, TasteFeature> Named) features)
    {
        Games = games;
        SetAside = setAside;
        _vectors = vectors;
        _lengths = lengths;
        _affinities = affinities;
        _byId = byId;
        _liked = liked;
        _candidates = candidates;
        _strengths = strengths;
        _taste = taste;
        _tasteSquare = NextGames.Square(taste);
        (_rarity, _unseenRarity, _named) = features;
    }

    /// <summary>The candidates, the best first.</summary>
    public IReadOnlyList<RankedGame> Games { get; }

    /// <summary>The games set aside that would be candidates otherwise, made of something a wish may ask for (among
    /// <see cref="Games"/>, or found by <see cref="Answering"/>): what the count of the games set aside and their
    /// list hold, so that neither shows a game that would not be proposed anyway.</summary>
    public IReadOnlyList<OwnedGame> SetAside { get; }

    /// <summary>One of <see cref="Games"/> with why it is proposed: its features, and the played games closest
    /// to it that weigh most in the taste.</summary>
    public NextGame Reasoned(RankedGame ranked)
    {
        // A game a wish found may say nothing of the taste: nothing played is close to it.
        if (!_vectors.TryGetValue(ranked.Game.GameId, out var vector))
        {
            return new NextGame(ranked.Game, ranked.Kind, ranked.Score, new NextGameReason(ranked.Features, []));
        }

        return new NextGame(ranked.Game, ranked.Kind, ranked.Score, new NextGameReason(ranked.Features, Like(vector, _lengths[ranked.Game.GameId], ranked.Game.GameId)));
    }

    /// <summary>
    /// A game outside the library, a wished one, weighed against the library's taste: made of its features as a
    /// game of the library is, each as rare as it is in the library (a feature no game of it has, as rare as one
    /// only one game has). A game the library owns too is weighed against the taste without its own part, as a next
    /// game is. With a wish, how well it answers it, as <see cref="Answering"/> scores a candidate; its lengths are
    /// the caller's to keep.
    /// </summary>
    /// <param name="gameId">The game, never given as close to itself when the library owns it too.</param>
    /// <param name="wishNamed">The tags the wish was read with, by name (<see cref="NextGames.Named"/>), when they are
    /// more than the library's: a genre or theme named like one must be that tag here too, or the wish would miss
    /// it.</param>
    public OutsideGame Outside(
        Guid gameId,
        IReadOnlyList<string> genres,
        IReadOnlyList<string> themes,
        IReadOnlyList<WeightedStoreTag> tags,
        Wish? wish,
        IReadOnlyDictionary<string, TasteFeature>? wishNamed = null)
    {
        var strengths = NextGames.Features(genres, themes, tags, _named);
        var vector = Weighed(strengths);
        var length = NextGames.Length(vector);

        double? taste = null;
        IReadOnlyList<ReasonFeature> features = [];
        IReadOnlyList<LikeGame> like = [];
        var own = length > 0 && _vectors.ContainsKey(gameId) ? _affinities[gameId] / length : 0;
        var (rests, restSquare) = NextGames.Without(vector, own, _taste, _tasteSquare);
        var shares = NextGames.Shares(vector, rests);
        if (length > 0 && restSquare > 0 && shares.Count > 0)
        {
            taste = NextGames.Closeness(vector, length, rests, restSquare);
            var total = shares.Sum(feature => feature.Part);
            features = [.. shares.Take(NextGames.ReasonFeatures).Select(feature => new ReasonFeature(feature.Key, feature.Part / total))];
            like = Like(vector, length, gameId);
        }

        double? answer = null;
        if (wish is { Asked.Count: > 0 })
        {
            var asked = wishNamed is null ? strengths : NextGames.Features(genres, themes, tags, wishNamed);
            var match = Wishes.Match(asked, wish, out var answers);
            if (match > 0)
            {
                answer = match + (Wishes.TasteWeight * (taste ?? 0));
                features = answers;
            }
        }

        return new OutsideGame(taste, features, like, answer);
    }

    /// <summary>
    /// The candidates never launched that are close to a game outside the library, a wished one, the closest
    /// first: what its owner could play instead of buying it. Whatever the taste: a game is close to another by
    /// what both are made of. None rather than a weak likeness (<see cref="NextGames.AlikeFrom"/>,
    /// <see cref="NextGames.AlikeFeatures"/>).
    /// </summary>
    /// <param name="gameId">The game, never given as close to itself when the library owns it too.</param>
    public IReadOnlyList<UnplayedGame> Unplayed(
        Guid gameId, IReadOnlyList<string> genres, IReadOnlyList<string> themes, IReadOnlyList<WeightedStoreTag> tags)
    {
        var vector = Weighed(NextGames.Features(genres, themes, tags, _named));
        var length = NextGames.Length(vector);
        return
        [
            .. _candidates
                .Select(candidate => candidate.Game)
                .Where(game => game.GameId != gameId && !OwnedGames.Launched(game) && _vectors.ContainsKey(game.GameId))
                .Where(game => vector.Keys.Count(_vectors[game.GameId].ContainsKey) >= NextGames.AlikeFeatures)
                .Select(game => (Game: game, Closeness: NextGames.Cosine(vector, length, _vectors[game.GameId], _lengths[game.GameId])))
                .Where(other => other.Closeness >= NextGames.AlikeFrom)
                .OrderByDescending(other => other.Closeness)
                .ThenBy(other => other.Game.GameId)
                .Take(NextGames.AlikeGames)
                .Select(other => new UnplayedGame(other.Game.GameId, other.Game.Name, other.Game.CoverSource, other.Game.NormallySeconds)),
        ];
    }

    /// <summary>The features of a game outside the library, each as rare as it is in the library.</summary>
    private Dictionary<TasteFeature, double> Weighed(IReadOnlyDictionary<TasteFeature, double> strengths) =>
        strengths.ToDictionary(feature => feature.Key, feature => feature.Value * _rarity.GetValueOrDefault(feature.Key, _unseenRarity));

    /// <summary>The played games closest to a game that weigh most in the taste, the closest first.</summary>
    private List<LikeGame> Like(IReadOnlyDictionary<TasteFeature, double> vector, double length, Guid self) =>
        [
            .. _liked
                .Where(id => id != self)
                .Select(id => (id, Closeness: NextGames.Cosine(vector, length, _vectors[id], _lengths[id]) * _affinities[id]))
                .Where(other => other.Closeness > 0)
                .OrderByDescending(other => other.Closeness)
                .ThenBy(other => other.id)
                .Take(NextGames.ReasonGames)
                .Select(other => new LikeGame(other.id, _byId[other.id].Name, _byId[other.id].Playtime)),
        ];

    /// <summary>
    /// The candidates that answer a wish (<see cref="Wishes.Match"/>), the best first: by how well they answer,
    /// and the taste (<see cref="Games"/>' score, none for a game the taste shares nothing with) weighed by
    /// <see cref="Wishes.TasteWeight"/>. Every candidate is looked at, not only those the taste proposes: a wish
    /// may ask for what was never played. A wish that asks for a length alone keeps <see cref="Games"/> as they
    /// are; its lengths are the caller's to keep. The reason's features are what answered the wish.
    /// </summary>
    public IReadOnlyList<RankedGame> Answering(Wish wish)
    {
        if (wish.Asked.Count == 0)
        {
            return Games;
        }

        var tastes = Games.ToDictionary(ranked => ranked.Game.GameId, ranked => ranked.Score);
        var answering = new List<RankedGame>();
        foreach (var (game, kind) in _candidates)
        {
            if (!_strengths.TryGetValue(game.GameId, out var strengths))
            {
                continue;
            }

            var match = Wishes.Match(strengths, wish, out var answers);
            if (match <= 0)
            {
                continue;
            }

            var score = match + (Wishes.TasteWeight * tastes.GetValueOrDefault(game.GameId));
            answering.Add(new RankedGame(game, kind, score, answers));
        }

        answering.Sort((a, b) =>
        {
            var order = b.Score.CompareTo(a.Score);
            return order != 0 ? order : OwnedGames.ByName(a.Game, b.Game);
        });
        return answering;
    }
}

/// <summary>When an owner set a game aside from the next games.</summary>
public sealed record SetAsideMark(Guid GameId, DateTimeOffset At);

/// <summary>A game of the library set aside from the next games, as in the library.</summary>
/// <param name="At">When it was set aside.</param>
/// <param name="Until">When it is a candidate again (<see cref="NextGames.SetAsideFor"/>).</param>
public sealed record SetAsideGame(OwnedGame Game, DateTimeOffset At, DateTimeOffset Until);

/// <summary>The games proposed, in order, and the part of them asked for.</summary>
/// <param name="Total">How many games are proposed in all, once filtered.</param>
/// <param name="SetAside">How many games of the library are set aside today (<see cref="NextGames.SetAsideFor"/>)
/// that would be proposed otherwise, whatever the filter.</param>
/// <param name="Games">The part asked for.</param>
/// <param name="Wish">The wish the games answer, as it was understood; null when none was made.</param>
public sealed record NextGamesPage(int Total, int SetAside, IReadOnlyList<NextGame> Games, Wish? Wish = null);

/// <summary>
/// The next game, stage 1: a taste worked out from what an owner played and said, and the games of their library
/// they did not play through, scored against it. Worked out at each read, like <see cref="StatusFromPlay"/>, from
/// what is kept anyway: nothing of it is stored but the games set aside.
///
/// A game is its features: the first tags its store's players gave it (<see cref="TagsKept"/>), each as strong as
/// its weight against the game's heaviest, and the genres and themes of the game database
/// (<see cref="GameDataStrength"/>); each feature weighed by how rare it is in the library (the logarithm of the
/// games over the games that have it), so a tag every game has says little. The taste is the sum of the played
/// games, each made of length one and weighed by its affinity (<see cref="Affinity"/>). A candidate's score is
/// the cosine between it and the taste without its own part: a game played, paused since, shapes the taste for
/// the others but never proposes itself. Measured on a library of 1,309 games (R.0, 2 December 2026): both
/// sources with the rarity give a top that holds; one source alone, or no rarity, does not.
/// </summary>
public static class NextGames
{
    /// <summary>The tags of a game kept, by their place: the first 16 (ranks 0 to 15), as measured.</summary>
    public const int TagsKept = 16;

    /// <summary>How strong a genre or a theme of the game database is, against a game's heaviest tag at 1.</summary>
    public const double GameDataStrength = 0.6;

    /// <summary>What a game set "to play" by hand gains: its owner said so.</summary>
    public const double ToPlayBonus = 0.05;

    /// <summary>What a paused game's score is multiplied by: a new game first, at a close score. A score
    /// under zero is divided by it instead, so a paused game is never placed before a new one by it.</summary>
    public const double PausedFactor = 0.9;

    /// <summary>How many of the first proposals each lead with another feature (their reason's first): the
    /// first proposals are spread over the sides of the taste, then the score alone orders the rest.</summary>
    public const int Spread = 6;

    /// <summary>What is left of a taste once a game's own part is taken out, below which it is rounding.</summary>
    private const double Rounding = 1e-9;

    /// <summary>The features a reason gives.</summary>
    public const int ReasonFeatures = 3;

    /// <summary>The played games a reason gives.</summary>
    public const int ReasonGames = 2;

    /// <summary>The least affinity a played game needs to be given as a reason: about an hour and a half, or a
    /// game finished or loved.</summary>
    public const double LikeAffinity = 0.5;

    /// <summary>The unplayed games said to be close to a wished one, at most.</summary>
    public const int AlikeGames = 3;

    /// <summary>The least cosine between two games for one to be said close to the other. Measured on the
    /// tags of 161 well-known Steam games (29 December 2026): one pair in a hundred reaches it (Hades and Dead Cells,
    /// Hollow Knight and Blasphemous), and under it the pairs stop being ones a player would make.</summary>
    public const double AlikeFrom = 0.5;

    /// <summary>The least features two games share for one to be said close to the other: two games known by the
    /// same genre or two alone have a cosine of 1, and nothing says they are alike.</summary>
    public const int AlikeFeatures = 5;

    /// <summary>How long a game set aside is not proposed. Then it is a candidate again, and comes back only if
    /// its score still places it.</summary>
    public static readonly TimeSpan SetAsideFor = TimeSpan.FromDays(30);

    /// <summary>What a game played says of the taste: the hours on a logarithm; under an hour, a little against;
    /// finished by hand, at least 1 and half as much again; dropped by hand, against; a favourite, at least 1
    /// and 3 more. A game never played and neither finished, dropped nor loved says nothing (0). A candidate
    /// never says against: its few minutes are no reason to propose it less.</summary>
    public static double Affinity(OwnedGame game, bool candidate)
    {
        var standing = game.Standing ?? GameStanding.None;
        var hand = standing.Status is { Origin: StatusOrigin.Hand } set ? set.Status : (GameStatus?)null;
        var favourite = standing.FavouriteSince is not null;
        var hours = (game.Playtime ?? TimeSpan.Zero).TotalHours;
        if (hours <= 0 && !favourite && hand is not (GameStatus.Finished or GameStatus.Dropped))
        {
            return 0;
        }

        var affinity = hours < 1 ? -0.3 : Math.Log(1 + hours);
        if (hand == GameStatus.Finished)
        {
            affinity = Math.Max(affinity, 1) * 1.5;
        }

        if (hand == GameStatus.Dropped)
        {
            affinity = -1;
        }

        if (favourite)
        {
            affinity = Math.Max(affinity, 1) + 3;
        }

        return candidate ? Math.Max(affinity, 0) : affinity;
    }

    /// <summary>Why a game of the library is a candidate, or null when it is not: finished or dropped by hand,
    /// said to have no end, being played, paused after its normal duration, missing from every store, or set
    /// aside.</summary>
    public static NextGameKind? KindOf(OwnedGame game, bool setAside)
    {
        var standing = game.Standing ?? GameStanding.None;
        if (setAside || standing.EndlessSince is not null || game.Entries.All(entry => entry.MissingSince is not null))
        {
            return null;
        }

        var underNormal = game.NormallySeconds is not > 0
            || (game.Playtime ?? TimeSpan.Zero) < TimeSpan.FromSeconds(game.NormallySeconds.Value);
        return standing.Status switch
        {
            { Status: GameStatus.ToPlay } => NextGameKind.ToPlay,
            { Status: GameStatus.Paused } when underNormal => NextGameKind.Paused,
            null when !OwnedGames.Launched(game) => NextGameKind.Never,

            // Played, but the store gives no last session to tell playing from paused: long since, as a store
            // keeps no date for the oldest sessions.
            null when underNormal => NextGameKind.Paused,
            _ => null,
        };
    }

    /// <summary>
    /// The library's candidates, the best first: the first <see cref="Spread"/> each leading with another
    /// feature, then by score. A game the taste without its own part shares nothing with is left out (so a library
    /// whose only games played are candidates proposes none of them), and so is one with no feature.
    /// </summary>
    /// <param name="games">The library, each game with its genres, themes and normal duration as the game
    /// database says them.</param>
    /// <param name="tags">The tags of each game, by game.</param>
    /// <param name="tagNames">The English name of each tag, by key, to know a tag and a genre or theme of the
    /// same name as one.</param>
    /// <param name="setAside">The games set aside today: left out, and those that would be proposed otherwise
    /// given in <see cref="NextGamesRanking.SetAside"/>.</param>
    public static NextGamesRanking Rank(
        IReadOnlyList<OwnedGame> games,
        IReadOnlyDictionary<Guid, IReadOnlyList<WeightedStoreTag>> tags,
        IReadOnlyDictionary<string, string> tagNames,
        IReadOnlySet<Guid> setAside)
    {
        var (strengths, vectors, rarity, named) = Vectors(games, tags, tagNames);

        // Each length worked out once: the taste, the scores and the reasons all divide by them.
        var lengths = vectors.ToDictionary(game => game.Key, game => Length(game.Value));

        var affinities = games.ToDictionary(
            game => game.GameId,
            game => Affinity(game, candidate: KindOf(game, setAside: false) is not null));
        var taste = Taste(vectors, lengths, affinities);

        // The games a reason may give: played enough to say something, in the order of the library.
        var liked = affinities.Where(game => game.Value > LikeAffinity && vectors.ContainsKey(game.Key)).Select(game => game.Key).ToList();
        List<(OwnedGame, NextGameKind)> candidates =
        [
            .. games.Select(game => (game, Kind: KindOf(game, setAside.Contains(game.GameId))))
                .Where(item => item.Kind is not null)
                .Select(item => (item.game, item.Kind!.Value)),
        ];

        // The games set aside are scored like the others, then left out before the first proposals are spread. A
        // library that says nothing of a taste proposes none, and a wish may still find its games.
        List<(RankedGame Next, TasteFeature Lead)> scored = taste.Count == 0 ? [] : Scored(games, vectors, lengths, affinities, taste);

        // A game set aside waits while it would be proposed otherwise, by the taste or by a wish: a wish finds any
        // candidate made of something, the taste's or not, so one set aside from a wish's answers can be put back.
        return new NextGamesRanking(
            SpreadOut([.. scored.Where(item => !setAside.Contains(item.Next.Game.GameId))]),
            [
                .. games.Where(game =>
                    setAside.Contains(game.GameId)
                    && strengths.ContainsKey(game.GameId)
                    && KindOf(game, setAside: false) is not null),
            ],
            vectors,
            lengths,
            affinities,
            games.ToDictionary(game => game.GameId),
            liked,
            candidates,
            strengths,
            taste,
            (rarity, strengths.Count > 1 ? Math.Log(strengths.Count) : 0, named));
    }

    /// <summary>The tags a genre or a theme of the same name is, by that name.</summary>
    /// <param name="keys">The tags the games carry, by key.</param>
    /// <param name="tagNames">The English name of each tag, by key.</param>
    public static Dictionary<string, TasteFeature> Named(IEnumerable<string> keys, IReadOnlyDictionary<string, string> tagNames)
    {
        var named = new Dictionary<string, TasteFeature>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (tagNames.TryGetValue(key, out var name))
            {
                named.TryAdd(name.Trim(), new TasteFeature(TasteFeatureKind.StoreTag, key));
            }
        }

        return named;
    }

    /// <summary>Each game's features as strong as they are, and each made of them weighed by how rare it is in
    /// the library. A game with no feature is left out of both, and one whose features every game has out of the
    /// second.</summary>
    private static (
        Dictionary<Guid, Dictionary<TasteFeature, double>> Strengths,
        Dictionary<Guid, Dictionary<TasteFeature, double>> Vectors,
        Dictionary<TasteFeature, double> Rarity,
        Dictionary<string, TasteFeature> Named) Vectors(
        IReadOnlyList<OwnedGame> games,
        IReadOnlyDictionary<Guid, IReadOnlyList<WeightedStoreTag>> tags,
        IReadOnlyDictionary<string, string> tagNames)
    {
        // In every game, the games without the tag included, or the same feature would be two.
        var named = Named(tags.Values.SelectMany(game => game).Select(tag => tag.Key), tagNames);

        var features = games
            .Select(game => (game, features: Features(game, tags.GetValueOrDefault(game.GameId) ?? [], named)))
            .Where(item => item.features.Count > 0)
            .ToDictionary(item => item.game.GameId, item => item.features);

        // The rarity of each feature in the library.
        var counts = new Dictionary<TasteFeature, int>();
        foreach (var feature in features.Values.SelectMany(game => game.Keys))
        {
            counts[feature] = counts.GetValueOrDefault(feature) + 1;
        }

        var rarity = counts.ToDictionary(count => count.Key, count => Math.Log((double)features.Count / count.Value));
        // A game whose features every game has says nothing: it has no length to be made of length one by.
        return (features, features
            .Select(game => (game.Key, Vector: game.Value.ToDictionary(feature => feature.Key, feature => feature.Value * rarity[feature.Key])))
            .Where(game => Length(game.Vector) > 0)
            .ToDictionary(game => game.Key, game => game.Vector), rarity, named);
    }

    /// <summary>The taste: each game played made of length one, weighed by what it says. Empty when the
    /// library says nothing of one.</summary>
    private static Dictionary<TasteFeature, double> Taste(
        IReadOnlyDictionary<Guid, Dictionary<TasteFeature, double>> vectors,
        IReadOnlyDictionary<Guid, double> lengths,
        IReadOnlyDictionary<Guid, double> affinities)
    {
        var taste = new Dictionary<TasteFeature, double>();
        foreach (var (id, affinity) in affinities)
        {
            if (affinity == 0 || !vectors.TryGetValue(id, out var vector))
            {
                continue;
            }

            var length = lengths[id];
            foreach (var (feature, value) in vector)
            {
                taste[feature] = taste.GetValueOrDefault(feature) + (affinity * value / length);
            }
        }

        return Length(taste) == 0 ? [] : taste;
    }

    /// <summary>The candidates scored against the taste, each without its own part, the best first, each with
    /// the feature its reason leads with, the games set aside included. A game the rest of the taste shares
    /// nothing with is left out.</summary>
    private static List<(RankedGame Next, TasteFeature Lead)> Scored(
        IReadOnlyList<OwnedGame> games,
        IReadOnlyDictionary<Guid, Dictionary<TasteFeature, double>> vectors,
        IReadOnlyDictionary<Guid, double> lengths,
        IReadOnlyDictionary<Guid, double> affinities,
        IReadOnlyDictionary<TasteFeature, double> taste)
    {
        var tasteSquare = Square(taste);
        var scored = new List<(RankedGame Next, TasteFeature Lead)>();
        foreach (var game in games)
        {
            if (!vectors.TryGetValue(game.GameId, out var vector) || KindOf(game, setAside: false) is not { } kind)
            {
                continue;
            }

            var length = lengths[game.GameId];
            var (rests, restSquare) = Without(vector, affinities.GetValueOrDefault(game.GameId) / length, taste, tasteSquare);
            if (restSquare <= 0)
            {
                continue;
            }

            var shares = Shares(vector, rests);
            if (shares.Count == 0)
            {
                continue;
            }

            var score = Closeness(vector, length, rests, restSquare);
            score = kind switch
            {
                NextGameKind.ToPlay => score + ToPlayBonus,
                NextGameKind.Paused => score > 0 ? score * PausedFactor : score / PausedFactor,
                _ => score,
            };

            var total = shares.Sum(feature => feature.Part);
            List<ReasonFeature> reason = [.. shares.Take(ReasonFeatures).Select(feature => new ReasonFeature(feature.Key, feature.Part / total))];
            scored.Add((new RankedGame(game, kind, score, reason), shares[0].Key));
        }

        // The best first; two games of the same score as in the library, by name, then by id: an order that
        // never depends on chance.
        scored.Sort((a, b) =>
        {
            var order = b.Next.Score.CompareTo(a.Next.Score);
            return order != 0 ? order : OwnedGames.ByName(a.Next.Game, b.Next.Game);
        });
        return scored;
    }

    /// <summary>The taste without what one game put in it (<see cref="Taste"/>: its affinity times the game made of
    /// length one), worked out on the game's own features alone, the others being the taste's as they are; and the
    /// square of the length of what is left, 0 when that is nothing.</summary>
    /// <param name="own">The game's affinity over its length; 0 for a game that put nothing in the taste.</param>
    internal static (Dictionary<TasteFeature, double> Rests, double RestSquare) Without(
        IReadOnlyDictionary<TasteFeature, double> vector, double own, IReadOnlyDictionary<TasteFeature, double> taste, double tasteSquare)
    {
        // What is left of a feature only this game gave is rounding, and counts as nothing.
        var rests = vector.ToDictionary(feature => feature.Key, feature =>
        {
            var whole = taste.GetValueOrDefault(feature.Key);
            var rest = whole - (own * feature.Value);
            return Math.Abs(rest) <= Rounding * Math.Abs(whole) ? 0 : rest;
        });
        var restSquare = tasteSquare + vector.Sum(feature =>
        {
            var whole = taste.GetValueOrDefault(feature.Key);
            return (rests[feature.Key] * rests[feature.Key]) - (whole * whole);
        });
        return (rests, restSquare <= Rounding * tasteSquare ? 0 : restSquare);
    }

    /// <summary>What a game shares with the taste, the heaviest first.</summary>
    internal static List<(TasteFeature Key, double Part)> Shares(
        IReadOnlyDictionary<TasteFeature, double> vector, IReadOnlyDictionary<TasteFeature, double> rests) =>
        [
            .. vector
                .Select(feature => (feature.Key, Part: feature.Value * rests[feature.Key]))
                .Where(feature => feature.Part > 0)
                .OrderByDescending(feature => feature.Part)
                .ThenBy(feature => feature.Key.Key, StringComparer.Ordinal),
        ];

    /// <summary>How close a game is to what <see cref="Without"/> left of the taste.</summary>
    internal static double Closeness(
        IReadOnlyDictionary<TasteFeature, double> vector, double length, IReadOnlyDictionary<TasteFeature, double> rests, double restSquare) =>
        vector.Sum(feature => feature.Value * rests[feature.Key]) / (length * Math.Sqrt(restSquare));

    /// <summary>The candidates in their order: the first <see cref="Spread"/> spread, one whose lead is already
    /// the lead of one chosen waiting its turn, then the others by score.</summary>
    private static List<RankedGame> SpreadOut(IReadOnlyList<(RankedGame Next, TasteFeature Lead)> scored)
    {
        var first = new List<RankedGame>();
        var leads = new HashSet<TasteFeature>();
        foreach (var (next, lead) in scored)
        {
            if (first.Count == Spread)
            {
                break;
            }

            if (leads.Add(lead))
            {
                first.Add(next);
            }
        }

        var taken = first.Select(next => next.Game.GameId).ToHashSet();
        return [.. first, .. scored.Select(item => item.Next).Where(next => !taken.Contains(next.Game.GameId))];
    }

    /// <summary>A game's features and their strength. A genre or theme named like a tag of the library
    /// (<paramref name="named"/>) is that tag, as strong as the stronger when the game has both.</summary>
    private static Dictionary<TasteFeature, double> Features(
        OwnedGame game, IReadOnlyList<WeightedStoreTag> tags, IReadOnlyDictionary<string, TasteFeature> named) =>
        Features(game.Genres, game.Themes, tags, named);

    /// <inheritdoc cref="Features(OwnedGame, IReadOnlyList{WeightedStoreTag}, IReadOnlyDictionary{string, TasteFeature})"/>
    internal static Dictionary<TasteFeature, double> Features(
        IReadOnlyList<string>? genres, IReadOnlyList<string>? themes, IReadOnlyList<WeightedStoreTag> tags, IReadOnlyDictionary<string, TasteFeature> named)
    {
        var strengths = new Dictionary<TasteFeature, double>();
        var heaviest = tags.Count > 0 ? tags.Max(tag => tag.Weight) : 0;
        if (heaviest > 0)
        {
            foreach (var tag in tags.Where(tag => tag.Rank < TagsKept && tag.Weight > 0))
            {
                var feature = new TasteFeature(TasteFeatureKind.StoreTag, tag.Key);
                strengths[feature] = Math.Max(strengths.GetValueOrDefault(feature), (double)tag.Weight / heaviest);
            }
        }

        void Add(TasteFeatureKind kind, IReadOnlyList<string>? words)
        {
            foreach (var word in words ?? [])
            {
                var feature = named.TryGetValue(word.Trim(), out var tag) ? tag : new TasteFeature(kind, word);
                strengths[feature] = Math.Max(strengths.GetValueOrDefault(feature), GameDataStrength);
            }
        }

        Add(TasteFeatureKind.Genre, genres);
        Add(TasteFeatureKind.Theme, themes);
        return strengths;
    }

    internal static double Length<TKey>(IReadOnlyDictionary<TKey, double> vector)
        where TKey : notnull =>
        Math.Sqrt(Square(vector));

    internal static double Square<TKey>(IReadOnlyDictionary<TKey, double> vector)
        where TKey : notnull =>
        vector.Values.Sum(value => value * value);

    internal static double Cosine(
        IReadOnlyDictionary<TasteFeature, double> a, double aLength, IReadOnlyDictionary<TasteFeature, double> b, double bLength) =>
        aLength == 0 || bLength == 0
            ? 0
            : a.Sum(feature => feature.Value * b.GetValueOrDefault(feature.Key)) / (aLength * bLength);
}
