namespace Respawn.Games.Ports;

/// <summary>The library use cases. Every refusal is a <see cref="GamesException"/>.</summary>
public interface ILibraryService
{
    /// <summary>Links a store account to an owner. The caller has proven the store account is the
    /// owner's. Linking it again changes nothing.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.LinkedToAnotherAccount"/>: a store account
    /// has one owner.</exception>
    Task<LinkedAccount> LinkAccountAsync(
        Guid ownerId, string source, string externalId, string? displayName, CancellationToken ct);

    /// <summary>The store accounts linked to an owner, the earliest link first.</summary>
    Task<IReadOnlyList<LinkedAccount>> GetLinkedAccountsAsync(Guid ownerId, CancellationToken ct);

    /// <summary>How many questions about the owner's games are still unanswered by the schedules apart from
    /// the sync whose answers the library list shows (IGDB, store tags): a number that changes when one is
    /// first answered, so a client knows its library may have gained details without a sync.</summary>
    Task<int> CountAwaitingDetailsAsync(Guid ownerId, CancellationToken ct);

    /// <summary>Unlinks a store account from its owner, and forgets everything that was read from it:
    /// the library it gave, its history and the source's answers. Nothing of it is kept, so nothing of
    /// it can ever be shown to whoever links that store account next, and linking it again starts from
    /// nothing. The games stay in the catalogue.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownLinkedAccount"/>: no such linked
    /// account, or not this owner's; the two are not told apart.</exception>
    Task UnlinkAccountAsync(Guid ownerId, Guid linkedAccountId, CancellationToken ct);

    /// <summary>
    /// Records what a store said of a linked account's library. Returns the snapshot's id.
    ///
    /// Always kept: the answer as a snapshot, dated when the source answered, and what it says of each
    /// game as an observation of that snapshot, beside the total that was known once it was read. The
    /// history of a library is read from these.
    ///
    /// Then the library itself, the best that is known, is brought up to date, by these rules.
    /// A game the catalogue did not know is added to it.
    /// A reading older than what is already known of a game changes nothing of it but the date it was
    /// first seen.
    /// A reading that does not say (no playtime, no date, no name) erases nothing, and a playtime of
    /// zero does not replace a known one.
    /// A game an earlier reading listed and this one does not is left as it was, unless the reading is
    /// complete (<see cref="LibraryReading.Complete"/>) and lists at least one game: the game is then
    /// noted as missing since that reading (<see cref="Ownership.MissingSince"/>), and stays in the
    /// library. No reading takes a game out of a library, however many leave it out: an answer may be
    /// cut short and still agree with itself, and a library must not empty itself on a store's bad
    /// day. Its owner decides (<see cref="RemoveGameAsync"/>); a reading that lists the game again
    /// clears the note.
    /// No reading puts a game back either: one its owner took out stays out, and a reading that lists
    /// it again is only noted (<see cref="Ownership.ListedAgainSince"/>), until a complete one leaves
    /// it out once more.
    /// What was played lately is the latest reading's word, or nothing: a window that moves is not
    /// carried over.
    /// A store entry takes the name its store now gives it; <see cref="ICatalogue.RenameAsync"/> says
    /// when the game follows.
    /// </summary>
    /// <exception cref="GamesException"><see cref="GamesError.UnknownLinkedAccount"/>.</exception>
    /// <exception cref="ArgumentException">The reading is dated in the future, or malformed.</exception>
    /// <remarks>Recording the same answer twice keeps it twice: totals are cumulative, so a history
    /// reads no playtime between the two.</remarks>
    Task<Guid> RecordLibraryAsync(Guid linkedAccountId, LibraryReading reading, CancellationToken ct);

    /// <summary>What an owner owns today, through every store account linked to them, the games noted
    /// as missing included: one item per
    /// game, in the order asked, and the part of it from <paramref name="offset"/> on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A negative offset, or a limit outside 1 to
    /// <see cref="Limits.LibraryPage"/>.</exception>
    Task<LibraryPage> GetLibraryAsync(Guid ownerId, LibrarySort sort, int offset, int limit, CancellationToken ct);

    /// <summary>An owner's taste, worked out from the whole library as for the next games, set-aside games
    /// left out as they are there.</summary>
    Task<OwnerTaste> GetTasteAsync(Guid ownerId, CancellationToken ct);

    /// <summary>The games of an owner's library proposed to play next, the best first
    /// (<see cref="NextGames.Rank"/>), each with its genres, themes, normal duration and tags as the library
    /// gives them, those the filter keeps, and the part of them from <paramref name="offset"/> on. The order
    /// is the whole list's: a filter leaves out games, never ranks again, so the first ones kept need not each
    /// lead with another feature (<see cref="NextGames.Spread"/>). A game set aside less than
    /// <see cref="NextGames.SetAsideFor"/> ago is left out, and counted whatever the filter when it would be
    /// proposed otherwise (<see cref="NextGamesRanking.SetAside"/>). With a wish, the candidates that answer it
    /// instead, in their own order (<see cref="NextGamesRanking.Answering"/>), of the lengths it says as well as the
    /// filter's, with the wish as it was understood.</summary>
    /// <param name="wish">What the owner feels like playing, in their words (<see cref="Wishes.Read"/>); null, or
    /// nothing but spaces, for none.</param>
    /// <exception cref="ArgumentOutOfRangeException">A negative offset, a limit outside 1 to
    /// <see cref="Limits.NextGamesPage"/>, or a wish longer than <see cref="Wishes.MostCharacters"/>.</exception>
    Task<NextGamesPage> GetNextGamesAsync(
        Guid ownerId, NextGamesFilter filter, string? wish, int offset, int limit, CancellationToken ct);

    /// <summary>The games of an owner's library set aside less than <see cref="NextGames.SetAsideFor"/> ago
    /// that would be proposed otherwise (<see cref="NextGamesRanking.SetAside"/>), the last set aside first, each as the
    /// library gives it.</summary>
    Task<IReadOnlyList<SetAsideGame>> GetSetAsideAsync(Guid ownerId, CancellationToken ct);

    /// <summary>The games of an owner's library that may be finished (<see cref="MaybeFinished.Offers"/>),
    /// the last played first, each with its normal duration as the game database says it. The owner answers
    /// each with its status (finished), the no-end mark, or "not finished"
    /// (<see cref="IGameService.SetNotFinishedAsync"/>).</summary>
    Task<IReadOnlyList<OwnedGame>> GetMaybeFinishedAsync(Guid ownerId, CancellationToken ct);

    /// <summary>An owner's library in figures, over the same games as <see cref="GetLibraryAsync"/>.</summary>
    Task<LibraryStats> GetStatsAsync(Guid ownerId, CancellationToken ct);

    /// <summary>What an owner played day by day since their library is read, over the same games as
    /// <see cref="GetLibraryAsync"/>: the growth of the totals between two readings in a row
    /// (<see cref="ILibraryStore.ListPlayedAsync"/>). Only the days from <paramref name="from"/> to
    /// <paramref name="to"/>, both included, when they are given: none when the last is before the
    /// first.</summary>
    Task<LibraryHistory> GetHistoryAsync(Guid ownerId, DateOnly? from, DateOnly? to, CancellationToken ct);

    /// <summary>Takes a game out of an owner's library: every entry of it its store no longer lists
    /// (<see cref="Ownership.MissingSince"/>). An entry a store still lists stays, and the game with
    /// it. What was known of the entries taken out is kept, and they stay out whatever the store says
    /// later.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.NotInLibrary"/>: the library does not
    /// have the game. <see cref="GamesError.StillListed"/>: no entry of it is missing.</exception>
    Task RemoveGameAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>Puts back in an owner's library everything they took out of a game, whether its store
    /// lists it again or not: an entry the store does not list comes back flagged as missing.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.NotRemoved"/>: nothing of the game was
    /// taken out.</exception>
    Task RestoreGameAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>Dismisses, for good, the notice that a store lists again a game its owner took out:
    /// the game stays out, and nothing the store says later raises the notice again. Dismissing it
    /// twice changes nothing.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.NotRemoved"/>: nothing of the game was
    /// taken out. <see cref="GamesError.NotBack"/>: no store lists it again.</exception>
    Task DismissReturnAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>The games an owner took out of their library, by name, each with whether a store lists
    /// it again (<see cref="RemovedGame.BackSince"/>).</summary>
    Task<IReadOnlyList<RemovedGame>> GetRemovedAsync(Guid ownerId, CancellationToken ct);
}
