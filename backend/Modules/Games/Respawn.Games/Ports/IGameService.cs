namespace Respawn.Games.Ports;

/// <summary>One game as an owner sees it, the cover they choose for it and what they say of it. No store
/// is asked.</summary>
public interface IGameService
{
    /// <summary>Sets a game's status by hand, for the owner alone, whether the game is in their library or
    /// not. It stays until they take it away, whatever they play; null takes it away, the game keeping what
    /// its sessions say, if anything. The same status again keeps its date.</summary>
    /// <param name="since">The date it was set, to put back a status as an earlier read gave it (an answer
    /// taken back); null for now. A date to come is taken as now.</param>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>.</exception>
    Task<GameStanding> SetStatusAsync(Guid ownerId, Guid gameId, GameStatus? status, DateTimeOffset? since, CancellationToken ct);

    /// <summary>Says a game has no end to reach, for the owner alone, or takes that back. Said again, it
    /// keeps its date.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>.</exception>
    Task<GameStanding> SetEndlessAsync(Guid ownerId, Guid gameId, bool endless, CancellationToken ct);

    /// <summary>Says a game is a favourite (a "coup de cœur"), for the owner alone, whether it is in their
    /// library or not and whatever its status, or takes that back. Said again, it keeps its date.</summary>
    /// <param name="since">The date it was said, to put back a favourite as an earlier read gave it (one
    /// taken back with an answer); null for now. A date to come is taken as now.</param>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>.</exception>
    Task<GameStanding> SetFavouriteAsync(Guid ownerId, Guid gameId, bool favourite, DateTimeOffset? since, CancellationToken ct);

    /// <summary>Sets a game aside from the next games for the owner, from now for
    /// <see cref="NextGames.SetAsideFor"/>, or takes that back (an undo). Set aside again, its time starts
    /// again. Then the game is a candidate like any other.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>.</exception>
    Task SetAsideAsync(Guid ownerId, Guid gameId, bool setAside, CancellationToken ct);

    /// <summary>Answers that a game offered as maybe finished is not (<see cref="MaybeFinished"/>), for the
    /// owner alone, with the time they played it so far: it is not offered again until played half as long
    /// again. Said again, the answer takes the time of now. False takes the answer back, and the game is
    /// offered again as long as it may be finished.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>; or
    /// <see cref="GamesError.NotInLibrary"/>, for an answer: a game not in the library has no time played;
    /// <see cref="GamesError.NotPlayed"/>, for an answer on a game of the library never played.</exception>
    Task<GameStanding> SetNotFinishedAsync(Guid ownerId, Guid gameId, bool notFinished, CancellationToken ct);

    /// <summary>Puts back an earlier answer that a game is not finished, its time and date as an earlier read
    /// gave them: taking back a later answer brings that one back rather than none. A date to come is taken
    /// as now, and a time longer than the game was played as the time it was played.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>; as for an answer of now,
    /// <see cref="GamesError.NotInLibrary"/> and <see cref="GamesError.NotPlayed"/>.</exception>
    Task<GameStanding> PutBackNotFinishedAsync(Guid ownerId, Guid gameId, NotFinishedAnswer answer, CancellationToken ct);

    /// <summary>Chooses the cover the owner sees for a game, by its source, among the game's
    /// (<see cref="GameCovers.Sources"/>); null, or the game's own cover's source, goes back to the
    /// game's own. Theirs alone: every other account keeps seeing what it chose.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>; or
    /// <see cref="GamesError.NoSuchCover"/>: the game has no cover from that source.</exception>
    Task<GameCovers> ChooseCoverAsync(Guid ownerId, Guid gameId, string? source, CancellationToken ct);

    /// <summary>A game of the catalogue, with what the owner owns of it: the game as their library
    /// gives it (<see cref="ILibraryService.GetLibraryAsync"/>), its rank among the games they
    /// launched, and its covers with the one they chose. A game the owner does not own is answered too, with no ownership: any game of the
    /// catalogue may be asked about. What was played of it over time is
    /// <see cref="IPlaytimeService.GetGameMonthsAsync"/>.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownGame"/>: the catalogue has no such
    /// game.</exception>
    Task<GameView> GetGameAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>The sources whose data the instance shows and credits: the game database, once the
    /// instance has access to it or holds anything it said. Empty otherwise.</summary>
    Task<IReadOnlyList<Credit>> GetCreditsAsync(CancellationToken ct);
}
