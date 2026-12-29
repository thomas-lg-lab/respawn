namespace Respawn.Games;

// One game as an owner sees it: the catalogue's record, what they own of it, and where it stands in
// their library. What they played of it over time is read apart (Playtime.cs).

/// <summary>A game as the catalogue has it: its canonical record and how each store knows it.</summary>
/// <param name="Id">The canonical record.</param>
/// <param name="Name">Null while no source has named the game.</param>
/// <param name="Stores">Its store entries, in no order; none for a record no store knows yet.</param>
public sealed record CatalogueGame(Guid Id, string? Name, IReadOnlyList<GameStore> Stores);

/// <summary>A game as one store knows it.</summary>
/// <param name="SteamOs">Whether it runs on SteamOS, as the store says; null while it does not.</param>
public sealed record GameStore(Guid StoreEntryId, string Source, string ExternalId, SteamOsSupport? SteamOs = null);

/// <summary>Where a game stands among the games its owner launched, by total playtime.</summary>
/// <param name="Position">One for the most played; two games played as long share theirs.</param>
/// <param name="Launched">How many games the owner launched, this one included
/// (<see cref="LibraryStats.Launched"/>).</param>
public sealed record GameRank(int Position, int Launched);

/// <summary>One game, as one owner sees it.</summary>
/// <param name="Game">The catalogue's record.</param>
/// <param name="Owned">The game in the owner's library, as the library gives it; null when it is not
/// in it.</param>
/// <param name="Rank">Null when the owner never launched it.</param>
/// <param name="Removed">What the owner took out of their library of it; null when nothing was.</param>
/// <param name="Covers">The covers the game has, and the one its owner chose.</param>
/// <param name="GameData">What the game database says of it, under the database's name; null when the
/// catalogue has nothing from it.</param>
/// <param name="HasHero">Whether a source has a wide image for the top of its page (<see cref="ImageKinds.Hero"/>).</param>
/// <param name="Standing">What the owner says of it, in their library or not; null read as
/// <see cref="GameStanding.None"/>.</param>
public sealed record GameView(
    CatalogueGame Game,
    OwnedGame? Owned,
    GameRank? Rank,
    RemovedGame? Removed,
    GameCovers Covers,
    GameDataSaid? GameData,
    bool HasHero = false,
    GameStanding? Standing = null);

/// <summary>The sources a game has a cover from, and the one an owner chose among them.</summary>
/// <param name="Sources">The stores that said where their cover is, by name, then the game database
/// when it gives one: the order a game's own cover is looked for in, its first being the cover shown
/// without a choice, the kept one's source once one is kept (<see cref="CoverOrigins.Sources"/>).
/// Empty when none has.</param>
/// <param name="Chosen">The source the owner chose, one of <paramref name="Sources"/>; null while they
/// chose none, or their choice is gone from them.</param>
public sealed record GameCovers(IReadOnlyList<string> Sources, string? Chosen);

/// <summary>What the game database says of a game, as its page shows it.</summary>
/// <param name="Source">The database, as the catalogue names it.</param>
/// <param name="Url">The game's page there, for a person to follow; null when the database gave none.</param>
/// <param name="Genres">Its genres, in the database's words and order; empty when it gave none.</param>
/// <param name="Themes">Its themes, likewise.</param>
/// <param name="Summary">What it is about, in the database's words (IGDB: English); null when none.</param>
/// <param name="TimeToBeat">How long players say it takes; null when none said.</param>
/// <param name="ReleasedOn">The day it first came out; null when the database does not say.</param>
/// <param name="Similar">The games of the owner's library the database lists as close to this one, in
/// its order, a few at most; none when it lists none the owner has.</param>
public sealed record GameDataSaid(
    string Source,
    string? Url,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Themes,
    string? Summary,
    TimeToBeat? TimeToBeat,
    DateOnly? ReleasedOn,
    IReadOnlyList<SimilarGame> Similar);

/// <summary>A game of the owner's library close to the one shown, as its row there says it.</summary>
/// <param name="Game">The game as the library has it: its name, its time, its cover.</param>
/// <param name="NormallySeconds">How long players say it takes at a normal pace; null when none said.</param>
public sealed record SimilarGame(OwnedGame Game, int? NormallySeconds);

/// <summary>A source whose data the instance shows, to be credited where its users can see it.</summary>
/// <param name="Source">The source, as the catalogue names it.</param>
/// <param name="Label">Its name, as people know it.</param>
/// <param name="Url">Its home page.</param>
public sealed record Credit(string Source, string Label, Uri Url);
