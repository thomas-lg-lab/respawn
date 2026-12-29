namespace Respawn.Games.Ports;

public interface IUnitOfWork
{
    /// <summary>Runs the work in one transaction, committed when it returns and rolled back when it
    /// throws. Writes to the catalogue run one at a time until the transaction ends, so two libraries
    /// recorded together cannot both add the same game. The work may run again from the start when the
    /// connection is lost on the way: it must only touch the database. Called from inside another
    /// run, the work joins that transaction, where Accounts' unit of work refuses it.</summary>
    Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct);
}

public static class UnitOfWork
{
    /// <summary><see cref="IUnitOfWork.RunAsync{T}"/> for work that gives nothing back.</summary>
    public static Task RunAsync(this IUnitOfWork unitOfWork, Func<Task> work, CancellationToken ct) =>
        unitOfWork.RunAsync(
            async () =>
            {
                await work();
                return true;
            },
            ct);
}

public interface ILinkedAccountStore
{
    Task<LinkedAccount?> FindAsync(string source, string externalId, CancellationToken ct);

    Task<LinkedAccount?> FindByIdAsync(Guid id, CancellationToken ct);

    Task AddAsync(LinkedAccount account, CancellationToken ct);

    /// <summary>The store accounts linked to an owner, in no order.</summary>
    Task<IReadOnlyList<LinkedAccount>> ListAsync(Guid ownerId, CancellationToken ct);

    /// <summary>Every linked account of the instance, in no order.</summary>
    Task<IReadOnlyList<LinkedAccount>> ListAllAsync(CancellationToken ct);

    /// <summary>Removes a linked account with everything that was read from it: its ownerships, its
    /// snapshots and what they said, and its syncs. The catalogue stays: a game and its store entries are the
    /// instance's, not the owner's.</summary>
    Task RemoveAsync(Guid id, CancellationToken ct);
}

public interface ISnapshotStore
{
    Task AddAsync(RawSnapshot snapshot, CancellationToken ct);

    /// <summary>Whether an answer of the instance (one with no linked account) was taken before
    /// <paramref name="before"/>.</summary>
    Task<bool> AnyInstanceAnswerBeforeAsync(DateTimeOffset before, CancellationToken ct);

    /// <summary>Removes at most <paramref name="limit"/> answers of the instance taken before
    /// <paramref name="before"/>, the oldest first, and none that anything kept still points to. Returns
    /// how many were removed.</summary>
    Task<int> RemoveInstanceAnswersBeforeAsync(DateTimeOffset before, int limit, CancellationToken ct);
}

public interface ISyncRunStore
{
    Task AddAsync(SyncRun run, CancellationToken ct);

    /// <summary>The runs started at that moment or later, of every linked account, in no order.</summary>
    Task<IReadOnlyList<SyncRun>> ListSinceAsync(DateTimeOffset since, CancellationToken ct);

    /// <summary>The run of a linked account that started last, if it ever had one.</summary>
    Task<SyncRun?> FindLatestAsync(Guid linkedAccountId, CancellationToken ct);

    /// <summary>The last run and the last one that succeeded, the latest started first, of each of these
    /// linked accounts, in one reading. An account that is not there any more is left out.</summary>
    Task<IReadOnlyDictionary<Guid, LatestRuns>> FindLatestAsync(IReadOnlyCollection<Guid> linkedAccountIds, CancellationToken ct);
}

public interface ICatalogue
{
    /// <summary>The store entries the catalogue already has among these, by their id in the store.</summary>
    Task<IReadOnlyDictionary<string, StoreEntry>> FindStoreEntriesAsync(
        string source, IReadOnlyCollection<string> externalIds, CancellationToken ct);

    /// <summary>Adds store entries, each with the canonical record it points to. The record takes the
    /// store's name, and remembers that it did.</summary>
    Task AddAsync(IReadOnlyCollection<NewStoreEntry> entries, DateTimeOffset at, CancellationToken ct);

    /// <summary>Gives store entries the name their store now says: a store entry's name is the store's
    /// word, and always follows it. The canonical record follows only the entry it took its name from:
    /// a record named otherwise since (by hand, by a merge, from another source) keeps its name, and so
    /// does one whose other entries are renamed, even from the same name.</summary>
    Task RenameAsync(IReadOnlyCollection<StoreEntryRename> renames, CancellationToken ct);

    /// <summary>A game with its store entries, in no order. Null when the catalogue has no such game.</summary>
    Task<CatalogueGame?> FindGameAsync(Guid gameId, CancellationToken ct);

    /// <summary>Whether the catalogue has this game.</summary>
    Task<bool> HasGameAsync(Guid gameId, CancellationToken ct);

    /// <summary>The names of these games, by game; null for one no source has named. A game the
    /// catalogue does not have is left out.</summary>
    Task<IReadOnlyDictionary<Guid, string?>> FindNamesAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct);

    /// <summary>The store entries of a game, in no order, each with where its store says its cover is.
    /// Null when the catalogue has no such game.</summary>
    Task<IReadOnlyList<CoverEntry>?> FindCoverEntriesAsync(Guid gameId, CancellationToken ct);

    /// <summary>The linked accounts that own or wish for at least one store entry whose store was never asked
    /// where its cover is, or was asked before <paramref name="askedBefore"/>, or was never asked where
    /// its wide image is, in no order.</summary>
    Task<IReadOnlyList<Guid>> ListAccountsWithCoverPathsDueAsync(DateTimeOffset askedBefore, CancellationToken ct);

    /// <summary>The store entries a linked account owns or wishes for whose store was never asked where their cover
    /// is, or was asked before <paramref name="askedBefore"/>, or was never asked where their wide image
    /// is, in no order.</summary>
    Task<IReadOnlyList<CoverEntry>> ListCoverPathsDueAsync(Guid linkedAccountId, DateTimeOffset askedBefore, CancellationToken ct);

    /// <summary>Keeps where a store says these entries' wide images are, and their covers' when
    /// <see cref="CoverPath.WithCover"/>, none included, and that it was asked at that moment.</summary>
    Task SetCoverPathsAsync(IReadOnlyCollection<CoverPath> paths, DateTimeOffset at, CancellationToken ct);

    /// <summary>Forgets where a store said an entry's wide image is, while it is still that place: the
    /// store's image host has nothing there. The store is asked again with the cover's place, at its
    /// time.</summary>
    Task ForgetHeroPathAsync(Guid storeEntryId, string path, CancellationToken ct);

    /// <summary>Forgets the game database's artwork of this id, whichever of its games gives it: its
    /// image host has nothing by that id. Read again with the rest of the game.</summary>
    Task ForgetArtworkAsync(string imageId, CancellationToken ct);

    /// <summary>The image a game shows for a kind in a slot (<see cref="ImageSlots"/>), when one is kept.</summary>
    Task<KeptImage?> FindImageAsync(Guid gameId, string kind, string slot, CancellationToken ct);

    /// <summary>Makes this the image the game shows for its kind in a slot, in the place of the one it
    /// showed there. Returns that one when it was another, whose file may go once no game shows it in
    /// any slot (<see cref="IsImageShownAsync"/>); null otherwise.</summary>
    Task<ImageName?> KeepImageAsync(Guid gameId, string slot, KeptImage image, CancellationToken ct);

    /// <summary>Whether a game shows this image, in any slot: its file is removed only once none does.</summary>
    Task<bool> IsImageShownAsync(ImageName image, CancellationToken ct);

    /// <summary>Says the source of the image a game shows for a kind in a slot was asked for it at that
    /// moment, and gave nothing newer.</summary>
    Task CheckedImageAsync(Guid gameId, string kind, string slot, DateTimeOffset at, CancellationToken ct);

    /// <summary>The image of a kind the game database gives a game (<see cref="GameDataCover"/>): its
    /// cover, or its artwork for <see cref="ImageKinds.Hero"/>.</summary>
    Task<GameDataCover> FindGameDataCoverAsync(Guid gameId, string kind, CancellationToken ct);

    /// <summary>Whether the game has a wide image (<see cref="ImageKinds.Hero"/>): one is kept for it, a
    /// store said where its own is, or the game database gives an artwork. False for a game the
    /// catalogue does not have.</summary>
    Task<bool> HasHeroAsync(Guid gameId, CancellationToken ct);

    /// <summary>What each of these games has a cover from (<see cref="CoverOrigins"/>); a game with no
    /// store entry is left out.</summary>
    Task<IReadOnlyDictionary<Guid, CoverOrigins>> FindCoverOriginsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct);

    /// <summary>What the game database said of each of these games: of the first of its store entries,
    /// in the order the covers are looked for, that the database knows. A game it knows by none of
    /// them is left out.</summary>
    Task<IReadOnlyDictionary<Guid, GameFacts>> FindGameFactsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct);

    /// <summary>The genres, themes and normal duration the game database said of each of these games, of the
    /// same store entry as <see cref="FindGameFactsAsync"/> and nothing else of its answer: what a read over
    /// a whole library needs. A game it knows by none of its entries is left out.</summary>
    Task<IReadOnlyDictionary<Guid, GameTraits>> FindGameTraitsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct);

    /// <summary>The catalogue's games that are each of these games of the game database, by its id: those
    /// with a store entry the database said is it. A game of the database none is is left out.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindGamesOfGameDataAsync(IReadOnlyCollection<string> gameDataIds, CancellationToken ct);

    /// <summary>Whether the catalogue holds anything the game database said of a game.</summary>
    Task<bool> HasGameDataAsync(CancellationToken ct);

    /// <summary>The stores, among these, that have a store entry the game database is to be asked
    /// about: never asked, or asked before the moment <paramref name="due"/> says for what it answered.</summary>
    Task<IReadOnlyList<string>> ListStoresWithGameDataDueAsync(IReadOnlyCollection<string> stores, GameDataDue due, CancellationToken ct);

    /// <summary>At most <paramref name="max"/> store entries of a store the game database is to be asked
    /// about: those never asked first, then those asked the longest ago.</summary>
    Task<IReadOnlyList<GameDataEntry>> ListGameDataDueAsync(string store, GameDataDue due, int max, CancellationToken ct);

    /// <summary>Keeps what the game database said of its games, one record per game for the whole
    /// instance, in the place of what it said before; then which of its games these store entries are,
    /// none included, and that it was asked at that moment. A game of the database no store entry is any
    /// more is forgotten.</summary>
    Task SetGameDataAsync(IReadOnlyCollection<GameFacts> games, IReadOnlyCollection<GameDataMatch> matches, DateTimeOffset at, CancellationToken ct);

    /// <summary>Keeps that the game database was asked about these store entries at that moment, and
    /// nothing else: it could not be read, so which of its games each one is stays as it was.</summary>
    Task SetGameDataAskedAsync(IReadOnlyCollection<Guid> storeEntryIds, DateTimeOffset at, CancellationToken ct);

    /// <summary>The stores, among these, that have a store entry never asked for its tags, or asked before
    /// <paramref name="askedBefore"/>.</summary>
    Task<IReadOnlyList<string>> ListStoresWithStoreTagsDueAsync(IReadOnlyCollection<string> stores, DateTimeOffset askedBefore, CancellationToken ct);

    /// <summary>At most <paramref name="max"/> store entries of a store to ask for their tags: those never
    /// asked first, then those asked the longest ago, before <paramref name="askedBefore"/>.</summary>
    Task<IReadOnlyList<StoreTagEntry>> ListStoreTagsDueAsync(string store, DateTimeOffset askedBefore, int max, CancellationToken ct);

    /// <summary>Keeps the names a store gives its tags, in the place of those it gave before; then the tags
    /// it gave these entries, in the place of theirs, none included, and that it was asked at that moment.
    /// Whether each runs on SteamOS is kept with them. An entry with null tags, which the store said nothing of,
    /// keeps what it had and is marked as asked.</summary>
    Task SetStoreTagsAsync(string store, IReadOnlyCollection<StoreTagName> names, IReadOnlyCollection<StoreEntryTags> tags, DateTimeOffset at, CancellationToken ct);

    /// <summary>The tags of each of these games, as keys (<see cref="StoreTagKeys"/>), over all their store
    /// entries, each once, the heaviest on its entry first. A game with none is left out.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> FindStoreTagsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct);

    /// <summary>The tags of each of these games in both shapes, from one reading of them: as
    /// <see cref="FindStoreTagsAsync"/> gives them, and with their weight and place, as one of the game's store
    /// entries has them: the first that has any, by store then entry, never tags mixed from two. A game with
    /// none is left out of both.</summary>
    Task<GameStoreTags> FindStoreTagsAndWeightsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct);

    /// <summary>Whether each of these games runs on SteamOS, as the first of its store entries that was rated
    /// says, by store then by the game's id in it. A game with none is left out.</summary>
    Task<IReadOnlyDictionary<Guid, SteamOsSupport>> FindSteamOsSupportAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct);

    /// <summary>Every tag the catalogue holds a name of, with its names, in no order.</summary>
    Task<IReadOnlyList<NamedStoreTag>> ListStoreTagNamesAsync(CancellationToken ct);

    /// <summary>When the store last gave the names of its tags; null while the catalogue holds none.</summary>
    Task<DateTimeOffset?> FindStoreTagNamesReadAtAsync(string store, CancellationToken ct);
}

/// <summary>Where the images an instance keeps are written: files of a data directory. An instance
/// given none has <see cref="NoImageStore"/>, which keeps nothing, and its covers are passed on from
/// their source at each request.</summary>
public interface IImageStore
{
    /// <summary>Whether images are kept at all.</summary>
    bool Keeps { get; }

    /// <summary>The kept image, to read and dispose of; null when there is no such file.</summary>
    Task<Stream?> OpenAsync(ImageName image, CancellationToken ct);

    /// <summary>Writes the image whole, or not at all: a reader never finds half of one. False when it
    /// could not be written (a full disk, a directory gone): the store says so in the log, and the
    /// image is passed on without being kept.</summary>
    Task<bool> WriteAsync(ImageName image, ReadOnlyMemory<byte> bytes, CancellationToken ct);

    /// <summary>Removes the image's file; nothing when there is none.</summary>
    void Delete(ImageName image);
}

/// <summary>An instance with no data directory: nothing is kept.</summary>
public sealed class NoImageStore : IImageStore
{
    public bool Keeps => false;

    public Task<Stream?> OpenAsync(ImageName image, CancellationToken ct) => Task.FromResult<Stream?>(null);

    public Task<bool> WriteAsync(ImageName image, ReadOnlyMemory<byte> bytes, CancellationToken ct) => Task.FromResult(false);

    public void Delete(ImageName image)
    {
    }
}

public interface ILibraryStore
{
    /// <summary>How many questions about the owner's games the library list shows the answer of are still
    /// unanswered: IGDB's data and the store's tags, one each per store entry the owner's accounts list. It
    /// goes down when one is first answered, with data or with none, and never when one is asked again.
    /// Covers and wide images are not counted: the list holds neither, and a cover's address does not change
    /// when its place is learnt.</summary>
    Task<int> CountAwaitingDetailsAsync(Guid ownerId, CancellationToken ct);

    /// <summary>What is known of a linked account's library, by store entry.</summary>
    Task<IReadOnlyDictionary<Guid, Ownership>> FindOwnershipsAsync(Guid linkedAccountId, CancellationToken ct);

    /// <summary>Keeps what a snapshot said, one row per game, and brings these ownerships to the state
    /// given. Ownerships that are not given are left as they were. What each game gained by this reading
    /// is kept too (<see cref="ListPlayedAsync"/>), and by every reading after it, which one taken earlier
    /// changes.</summary>
    Task RecordAsync(
        Guid linkedAccountId,
        Guid snapshotId,
        IReadOnlyCollection<Observation> said,
        IReadOnlyCollection<Ownership> owned,
        CancellationToken ct);

    /// <summary>Every way the owner owns a game today, in no order: the ownerships of their linked
    /// accounts, those noted as missing included, without those that left the library. Each with the
    /// source of the cover the owner chose for its game, and what they say of it.</summary>
    Task<IReadOnlyList<OwnedEntry>> ListAsync(Guid ownerId, CancellationToken ct);

    /// <summary>The same for one game alone: the ways the owner owns it today, each with what they say of
    /// it; empty when it is not in their library.</summary>
    Task<IReadOnlyList<OwnedEntry>> ListGameAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>The time zone the owner's days are counted in, by its IANA name; null while they have none,
    /// and their days are UTC days.</summary>
    Task<string?> FindTimeZoneAsync(Guid ownerId, CancellationToken ct);

    /// <summary>Whether the database counts days in this time zone: an IANA name it knows, never an offset
    /// written as a name ("UTC+3"), which it would read the other way round.</summary>
    Task<bool> KnowsTimeZoneAsync(string timeZone, CancellationToken ct);

    /// <summary>Keeps the time zone the owner's days are counted in, set at that moment, and, when
    /// <paramref name="rewrite"/>, writes again the day of every gain of their linked accounts by it. Run
    /// inside the catalogue's lock, so that no reading is recorded by the zone before.</summary>
    Task SetTimeZoneAsync(Guid ownerId, string timeZone, DateTimeOffset at, bool rewrite, CancellationToken ct);

    /// <summary>The source of the cover the owner chose for a game; null while they chose none.</summary>
    Task<string?> FindCoverChoiceAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>Keeps the owner's choice of a cover for a game, made at that moment, in the place of the
    /// one they made before; null forgets it.</summary>
    Task SetCoverChoiceAsync(Guid ownerId, Guid gameId, string? source, DateTimeOffset at, CancellationToken ct);

    /// <summary>What the owner says of a game: its status, whether it has no end, whether it is not
    /// finished, and whether it is a favourite;
    /// <see cref="GameStanding.None"/> while they said nothing.</summary>
    Task<GameStanding> FindStandingAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>Keeps the status the owner set by hand on a game, at that moment, in the place of the one
    /// they set before; the same status again keeps its first date. Null forgets it.</summary>
    Task SetStatusAsync(Guid ownerId, Guid gameId, GameStatus? status, DateTimeOffset at, CancellationToken ct);

    /// <summary>Notes that the owner says a game has no end, at that moment, or forgets it. Said again, it
    /// keeps its first date.</summary>
    Task SetEndlessAsync(Guid ownerId, Guid gameId, bool endless, DateTimeOffset at, CancellationToken ct);

    /// <summary>Notes that the owner says a game is a favourite, at that moment, or forgets it. Said again,
    /// it keeps its first date.</summary>
    Task SetFavouriteAsync(Guid ownerId, Guid gameId, bool favourite, DateTimeOffset at, CancellationToken ct);

    /// <summary>Notes that the owner set a game aside at that moment, in the place of the time they did
    /// before, or forgets it.</summary>
    Task SetAsideAsync(Guid ownerId, Guid gameId, bool setAside, DateTimeOffset at, CancellationToken ct);

    /// <summary>The games the owner set aside since that moment, each with when, in no order.</summary>
    Task<IReadOnlyList<SetAsideMark>> ListSetAsideAsync(Guid ownerId, DateTimeOffset since, CancellationToken ct);

    /// <summary>Keeps the owner's answer that a game is not finished, with the time played when it was
    /// given and at that moment, in the place of the one they gave before; null forgets it.</summary>
    Task SetNotFinishedAsync(Guid ownerId, Guid gameId, TimeSpan? playtime, DateTimeOffset at, CancellationToken ct);

    /// <summary>What is known of a game through each of an owner's linked accounts, in the library or
    /// out of it, in no order. Empty when they never owned it.</summary>
    Task<IReadOnlyList<AccountOwnership>> FindGameOwnershipsAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>Brings these ownerships, which exist, to the state given.</summary>
    Task SaveAsync(IReadOnlyCollection<AccountOwnership> owned, CancellationToken ct);

    /// <summary>The ownerships the owner took out of their library, in no order. Only those of one game
    /// when <paramref name="gameId"/> is given.</summary>
    Task<IReadOnlyList<RemovedEntry>> ListRemovedAsync(Guid ownerId, Guid? gameId, CancellationToken ct);

    /// <summary>When the first of the readings that listed one of these ownerships was taken: the
    /// earliest <see cref="OwnedEntry.FirstSeenAt"/> of <see cref="ListAsync"/>, without reading the
    /// library. Null while the owner owns nothing.</summary>
    Task<DateTimeOffset?> FindFirstSeenAsync(Guid ownerId, CancellationToken ct);

    /// <summary>What the owner played, per day and per game, in no order, over the same ownerships as
    /// <see cref="ListAsync"/>. For each of them, the readings that knew a total
    /// (<see cref="Observation.KnownPlaytime"/>) are taken in the order of their dates: a total greater
    /// than the one before is played time, dated by the reading that shows it; the first one is where
    /// the count starts and gives nothing, and a total that went down gives nothing either. Only the
    /// days from <paramref name="from"/> to <paramref name="to"/>, both included, when they are given;
    /// a growth is still counted from the reading before, whatever its day. Only one game when
    /// <paramref name="gameId"/> is given. The gains are those <see cref="RecordAsync"/> kept, so what
    /// this costs is what the days asked hold, however long the history is.</summary>
    Task<IReadOnlyList<PlayedDay>> ListPlayedAsync(Guid ownerId, Guid? gameId, DateOnly? from, DateOnly? to, CancellationToken ct);
}

public interface IYearReviewStore
{
    /// <summary>The years whose review is kept, for each of these linked accounts, asked at once; an
    /// account with none is left out.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlySet<int>>> ListYearsAsync(IReadOnlyCollection<Guid> linkedAccountIds, CancellationToken ct);

    /// <summary>Keeps the review of a year: which snapshot it is, and what it says per month and per game.
    /// A year kept already is replaced whole.</summary>
    Task RecordAsync(Guid linkedAccountId, int year, Guid snapshotId, IReadOnlyCollection<MonthPlayed> months, CancellationToken ct);

    /// <summary>The years kept for each of an owner's linked accounts, whether the review of each
    /// says anything was played (a review kept with no month says nothing was), and whether that
    /// account's own readings counted any time in that year, by the days of its gains.</summary>
    Task<IReadOnlyList<(Guid LinkedAccountId, int Year, bool Played, bool ReadingsCounted)>> ListOwnerYearsAsync(Guid ownerId, CancellationToken ct);

    /// <summary>What an owner played per month and per game, from every review kept of their linked
    /// accounts, added up, in no order: a month and a game come once, however many accounts or store
    /// entries played it. A game they no longer own is in it: a review counts what was played.
    /// Only one game when <paramref name="gameId"/> is given, and only the month
    /// <paramref name="month"/> is the first day of when it is: the other rows are not read.</summary>
    Task<IReadOnlyList<PlayedMonth>> ListPlayedAsync(Guid ownerId, Guid? gameId, DateOnly? month, CancellationToken ct);
}

public interface IWishlistStore
{
    /// <summary>When the wishlist of each linked account was last read; an account never read is left out.</summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ListReadAtAsync(CancellationToken ct);

    /// <summary>Keeps a reading of a linked account's wishlist: which snapshot it is, when it was read, and
    /// the games it holds, which replace those of the reading before.</summary>
    Task RecordAsync(Guid linkedAccountId, Guid snapshotId, DateTimeOffset readAt, IReadOnlyCollection<WishedEntry> wishes, CancellationToken ct);

    /// <summary>What an owner wishes for, from every wishlist kept of their linked accounts: a game once,
    /// however many accounts or store entries wish it.</summary>
    Task<OwnerWishlist> ListAsync(Guid ownerId, CancellationToken ct);
}

public interface IPriceStore
{
    /// <summary>The countries some wished entry of the store is due in: the country of an owner who wishes it
    /// (their own, or <paramref name="defaultCountry"/> while they chose none), where it was not asked about
    /// since <paramref name="dueBefore"/>, or never, or its discount ended since. One the store was asked about
    /// and left out, or still gave with a discount that ended, is due again once that was before
    /// <paramref name="retryBefore"/>.</summary>
    Task<IReadOnlyList<string>> ListCountriesDueAsync(
        string store, string defaultCountry, DateTimeOffset dueBefore, DateTimeOffset retryBefore, DateTimeOffset now, CancellationToken ct);

    /// <summary>The wished entries of the store due in a country, as <see cref="ListCountriesDueAsync"/> says,
    /// the longest not asked about first, at most <paramref name="max"/>.</summary>
    Task<IReadOnlyList<PriceDue>> ListDueAsync(
        string store, string country, string defaultCountry, DateTimeOffset dueBefore, DateTimeOffset retryBefore, DateTimeOffset now, int max, CancellationToken ct);

    /// <summary>Keeps what a reading says of these entries in a country: the price as it stands, and, when it
    /// changed, the end of the price before and the start of the new one. Of an entry the reading says nothing
    /// of, only that it was asked about.</summary>
    Task RecordAsync(string country, DateTimeOffset readAt, IReadOnlyCollection<PriceRecord> records, CancellationToken ct);

    /// <summary>The price of each of these games in a country, from the cheapest of its store entries read
    /// there; a game none of whose entries was read there is left out.</summary>
    Task<IReadOnlyDictionary<Guid, GamePrice>> ListForGamesAsync(IReadOnlyCollection<Guid> gameIds, string country, CancellationToken ct);

    /// <summary>The prices a game had in a country, the earliest first: those of the store entry it costs least
    /// through as it was last read, as <see cref="ListForGamesAsync"/> chooses it, or of one that had a price when
    /// none has any more. Empty while no entry of it was read there with a price.</summary>
    Task<IReadOnlyList<PricePeriod>> ListHistoryAsync(Guid gameId, string country, CancellationToken ct);

    /// <summary>The country an owner chose for prices; null while they chose none.</summary>
    Task<string?> FindCountryAsync(Guid ownerId, CancellationToken ct);

    /// <summary>Keeps the country an owner chose for prices.</summary>
    Task SetCountryAsync(Guid ownerId, string country, DateTimeOffset at, CancellationToken ct);
}

/// <summary>A store's prices, read by a connector. Nothing here needs an access to the store: its prices are
/// public, and are asked for without the instance's key or an owner's.</summary>
public interface IPriceSource
{
    /// <summary>The store it reads, as store entries name it.</summary>
    string Source { get; }

    /// <summary>The most games asked about in one request.</summary>
    int GamesPerRequest { get; }

    /// <summary>The prices of these games in a country, by the game's id in the store. An id that cannot be a
    /// game of the store is not sent; when none is left, nothing is asked.</summary>
    /// <param name="country">ISO 3166 two letters, upper case, as <see cref="StoreCountries.Normalize"/> gives.</param>
    /// <param name="externalIds">At most <see cref="GamesPerRequest"/> ids.</param>
    /// <param name="currency">The country's currency when an earlier reading of the turn gave it
    /// (<see cref="PriceReading.Currency"/>): it is not asked again. Null to have it asked when needed.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    /// <exception cref="ArgumentException">Not a country, or too many ids.</exception>
    Task<PriceReading> ReadPricesAsync(string country, IReadOnlyCollection<string> externalIds, string? currency, CancellationToken ct);
}

/// <summary>A store's wishlist of an account, read by a connector.</summary>
public interface IWishlistSource
{
    /// <summary>The store it reads, as linked accounts name it (<see cref="LinkedAccount.Source"/>).</summary>
    string Source { get; }

    /// <summary>Reads the wishlist of one account, with the names of its games. A wishlist the store does
    /// not show is a reading that lists nothing, not a failure; names the store could not give are left
    /// out, not a failure either.</summary>
    /// <param name="externalId">The account, as the store names it.</param>
    /// <param name="credential">The owner's own access, when they gave one; the store is asked without
    /// the instance's otherwise.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    /// <exception cref="ArgumentException">Not an account id of this store.</exception>
    Task<WishlistReading> ReadWishlistAsync(string externalId, string? credential, CancellationToken ct);
}

/// <summary>A store's review of a year of an account, read by a connector: what it played per month.</summary>
public interface IYearReviewSource
{
    /// <summary>The store it reads, as linked accounts name it (<see cref="LinkedAccount.Source"/>).</summary>
    string Source { get; }

    /// <summary>Reads the review of one year. A year the store has no review of is a reading that says
    /// so (<see cref="YearReading.Exists"/>), not a failure.</summary>
    /// <param name="externalId">The account, as the store names it.</param>
    /// <param name="year">The year.</param>
    /// <param name="credential">The owner's own access, when they gave one; the instance's otherwise.
    /// One given is the only one tried, as for <see cref="ILibrarySource"/>.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    /// <exception cref="ArgumentException">Not an account id of this store.</exception>
    Task<YearReading> ReadYearAsync(string externalId, int year, string? credential, CancellationToken ct);
}

/// <summary>A store's libraries, read by a connector: an outbound adapter in a project of its own,
/// which knows the store and nothing of the catalogue.</summary>
public interface ILibrarySource
{
    /// <summary>The store it reads, as linked accounts name it (<see cref="LinkedAccount.Source"/>).</summary>
    string Source { get; }

    /// <summary>The window the store counts recent playtime over (<see cref="OwnedItem.RecentPlaytime"/>;
    /// Steam: two weeks). Once a reading is older than that, nothing of what it said was played lately
    /// is recent any more.</summary>
    TimeSpan RecentWindow { get; }

    /// <summary>Reads the library of one account of the store, by the id the store gives that account.
    /// A library the store does not show (a profile made private) is a reading that lists nothing,
    /// not a failure.</summary>
    /// <param name="externalId">The account, as the store names it.</param>
    /// <param name="credential">The owner's own access to the store (a key, a token), when they gave
    /// one (<see cref="ICredentialStore"/>); null to read with the instance's. One given is the only
    /// one tried: a store that refuses it is a failure, never a reading with the instance's.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    /// <exception cref="ArgumentException">Not an account id of this store.</exception>
    Task<LibraryReading> ReadLibraryAsync(string externalId, string? credential, CancellationToken ct);

    /// <summary>Whether this can be an owner's access to the store, by its shape alone: what cannot is
    /// refused before it is kept, and never sent to the store.</summary>
    bool IsCredential(string credential);
}

/// <summary>A game database, read by a connector: what it knows of the games of the stores. It is asked
/// with the instance's access alone, never an owner's; an instance given none runs without it.</summary>
public interface IGameDataSource
{
    /// <summary>The database, as the catalogue names it.</summary>
    string Source { get; }

    /// <summary>The stores whose games it is asked about, as store entries name them.</summary>
    IReadOnlyCollection<string> Stores { get; }

    /// <summary>Whether the instance has an access to it now: when not, nothing is asked. Read again each
    /// time: an access may be given after the app started.</summary>
    bool HasAccess { get; }

    /// <summary>The most games of a store asked about at once.</summary>
    int MatchesPerRequest { get; }

    /// <summary>Its name, as people know it, for the credit its terms ask for.</summary>
    string Label { get; }

    /// <summary>Its home page, which the credit leads to.</summary>
    Uri Home { get; }

    /// <summary>A cover from its image host, by the id its games give it (<see cref="GameFacts.CoverImageId"/>),
    /// or null when the host has no such image. Nothing here needs the instance's access: its images are
    /// public.</summary>
    /// <exception cref="SourceException">The image host could not be read.</exception>
    Task<Cover?> ReadCoverAsync(string imageId, CancellationToken ct);

    /// <summary>An artwork from its image host, by the id its games give it (<see cref="GameFacts.ArtworkImageId"/>),
    /// in the size of a wide image across a page, or null when the host has no such image. Public, as a
    /// cover is.</summary>
    /// <exception cref="SourceException">The image host could not be read.</exception>
    Task<Cover?> ReadArtworkAsync(string imageId, CancellationToken ct);

    /// <summary>The most of its own games asked about at once (<see cref="ReadGamesAsync"/>).</summary>
    int GamesPerRequest { get; }

    /// <summary>What it knows of some of its games: names, genres, themes, a summary, a cover and how
    /// long they take. An id that cannot be one of its games is not sent; when none is left, nothing is
    /// asked.</summary>
    /// <param name="gameIds">At most <see cref="GamesPerRequest"/> ids of its games, as matches give them.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The database could not be read, or the instance has no access
    /// to it (<see cref="SourceError.NotConfigured"/>).</exception>
    /// <exception cref="ArgumentException">Too many ids.</exception>
    Task<GamesReading> ReadGamesAsync(IReadOnlyCollection<string> gameIds, CancellationToken ct);

    /// <summary>Which games of the database these games of a store are. An id that cannot be a game of
    /// the store is not sent; when none is left, nothing is asked.</summary>
    /// <param name="store">The store, as store entries name it.</param>
    /// <param name="externalIds">At most <see cref="MatchesPerRequest"/> ids of games in the store.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The database could not be read, or the instance has no access
    /// to it (<see cref="SourceError.NotConfigured"/>).</exception>
    /// <exception cref="ArgumentException">A store the database is not asked about, or too many ids.</exception>
    Task<MatchReading> MatchAsync(string store, IReadOnlyCollection<string> externalIds, CancellationToken ct);
}

/// <summary>The tags a store's players give its games, read by a connector. Nothing here needs an access to
/// the store: its tags are public, and are asked for without the instance's key or an owner's.</summary>
public interface IStoreTagSource
{
    /// <summary>The store it reads, as store entries name it.</summary>
    string Source { get; }

    /// <summary>The most games asked about in one request.</summary>
    int GamesPerRequest { get; }

    /// <summary>The tags of these games, the heaviest first, by the game's id in the store. An id that
    /// cannot be a game of the store is not sent, and is said to have none; when none is left, nothing is
    /// asked.</summary>
    /// <param name="externalIds">At most <see cref="GamesPerRequest"/> ids.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    /// <exception cref="ArgumentException">Too many ids.</exception>
    Task<StoreTagsReading> ReadTagsAsync(IReadOnlyCollection<string> externalIds, CancellationToken ct);

    /// <summary>The names of the store's tags, in every language of <see cref="StoreTagSchedule.Languages"/>.</summary>
    /// <exception cref="SourceException">The store could not be read.</exception>
    Task<StoreTagNamesReading> ReadTagNamesAsync(CancellationToken ct);
}

/// <summary>A store's covers, read by a connector. Nothing here needs an access to the store: a cover
/// is public, and is asked for without the instance's key or an owner's.</summary>
public interface ICoverSource
{
    /// <summary>The store it reads, as store entries name it.</summary>
    string Source { get; }

    /// <summary>The most games the store says the covers' places of in one answer.</summary>
    int PathsPerRequest { get; }

    /// <summary>The cover of one game of the store, or null when the store has none.</summary>
    /// <param name="externalId">The game's id in the store.</param>
    /// <param name="path">Where the store said the cover is (<see cref="ReadCoverPathsAsync"/>), when
    /// it was asked and said; the connector then looks there first.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    Task<Cover?> ReadCoverAsync(string externalId, string? path, CancellationToken ct);

    /// <summary>The wide image of one game of the store (<see cref="ImageKinds.Hero"/>), or null when
    /// the store has none or did not say where it is: there is no address every game's had.</summary>
    /// <param name="externalId">The game's id in the store.</param>
    /// <param name="path">Where the store said the image is (<see cref="ReadCoverPathsAsync"/>).</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    Task<Cover?> ReadHeroAsync(string externalId, string? path, CancellationToken ct);

    /// <summary>Where the store says the images of these games are, by the game's id in the store: the
    /// cover and the wide image, each a short text the connector understands, never an image nor a whole
    /// address; <see cref="ArtPaths.None"/> for a game the store answers about and knows no image of, or
    /// does not know, and for an id that cannot be a game of the store, which is not sent. A game the
    /// answer says nothing about is left out.</summary>
    /// <param name="externalIds">At most <see cref="PathsPerRequest"/> ids.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">The store could not be read.</exception>
    Task<IReadOnlyDictionary<string, ArtPaths>> ReadCoverPathsAsync(IReadOnlyCollection<string> externalIds, CancellationToken ct);
}
