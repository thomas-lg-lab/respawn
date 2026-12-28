using Respawn.Games.Ports;

namespace Respawn.Games.Services;

/// <summary>Libraries: which store account is whose, and what a store's answer becomes in the catalogue.
/// It never talks to a store: a connector reads, and hands the reading over.</summary>
public sealed class LibraryService(
    IUnitOfWork unitOfWork,
    ILinkedAccountStore linkedAccounts,
    ISnapshotStore snapshots,
    ICatalogue catalogue,
    ILibraryStore library,
    IEnumerable<ILibrarySource> sources,
    IGameDataSource gameData,
    IEnumerable<IAccountGate> gates,
    TimeProvider clock) : ILibraryService
{
    /// <summary>How far ahead of this clock a source's may be. A reading dated later than that is a
    /// mistake, and would make every later one look old.</summary>
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    public Task<LinkedAccount> LinkAccountAsync(
        Guid ownerId, string source, string externalId, string? displayName, CancellationToken ct)
    {
        CheckSource(source);
        CheckLength(externalId, Limits.ExternalId, nameof(externalId));
        var name = Clean(displayName, Limits.DisplayName);

        return unitOfWork.RunAsync(
            async () =>
            {
                if (await linkedAccounts.FindAsync(source, externalId, ct) is { } existing)
                {
                    return existing.OwnerId == ownerId
                        ? existing
                        : throw new GamesException(GamesError.LinkedToAnotherAccount);
                }

                var linked = new LinkedAccount(Guid.CreateVersion7(), ownerId, source, externalId, name, clock.GetUtcNow());
                await linkedAccounts.AddAsync(linked, ct);
                return linked;
            },
            ct);
    }

    public async Task<IReadOnlyList<LinkedAccount>> GetLinkedAccountsAsync(Guid ownerId, CancellationToken ct) =>
        [.. (await linkedAccounts.ListAsync(ownerId, ct)).OrderBy(account => account.LinkedAt).ThenBy(account => account.Id)];

    public Task<int> CountAwaitingDetailsAsync(Guid ownerId, CancellationToken ct) =>
        library.CountAwaitingDetailsAsync(ownerId, ct);

    public async Task UnlinkAccountAsync(Guid ownerId, Guid linkedAccountId, CancellationToken ct)
    {
        var unlinked = await unitOfWork.RunAsync(
            async () =>
            {
                // Under the lock a reading takes: a reading on its way ends first, or finds no account.
                var account = await linkedAccounts.OwnedAsync(ownerId, linkedAccountId, ct);
                await linkedAccounts.RemoveAsync(account.Id, ct);
                return account.Id;
            },
            ct);

        // Nothing is remembered of an account gone: when it was tried, what its store answered.
        foreach (var gate in gates)
        {
            gate.ForgetAccount(unlinked);
        }
    }

    public Task<Guid> RecordLibraryAsync(Guid linkedAccountId, LibraryReading reading, CancellationToken ct)
    {
        CheckLength(reading.Kind, Limits.SnapshotKind, nameof(reading));
        if (reading.Payload is null || reading.Items is null)
        {
            throw new ArgumentException("a reading has a payload and a list of games, empty when it lists none", nameof(reading));
        }

        var takenAt = reading.TakenAt.ToUniversalTime();
        if (takenAt > clock.GetUtcNow() + ClockSkew)
        {
            throw new ArgumentException("the reading is dated in the future", nameof(reading));
        }

        var items = Items(reading);

        // An empty answer is what a profile made private looks like: never the proof of an empty library.
        var complete = reading.Complete && items.Count > 0;

        return unitOfWork.RunAsync(
            async () =>
            {
                var account = await linkedAccounts.FindByIdAsync(linkedAccountId, ct)
                    ?? throw new GamesException(GamesError.UnknownLinkedAccount);
                var now = clock.GetUtcNow();

                // The answer first, as it came: everything below can be derived from it again.
                var snapshot = new RawSnapshot(
                    Guid.CreateVersion7(), account.Source, reading.Kind, takenAt, now, account.Id, reading.Payload, complete);
                await snapshots.AddAsync(snapshot, ct);

                // A game the catalogue does not know gets a canonical record of its own.
                var (known, entries) = await catalogue.EnsureAsync(
                    account.Source, [.. items.Select(item => (item.ExternalId, item.Name))], now, ct);

                // What the reading says is kept whole; what is known only moves by the rules.
                var before = await library.FindOwnershipsAsync(account.Id, ct);
                var owned = new List<Ownership>();
                var said = new List<Observation>();

                // A store that hides the playtime answers zero for every game. A reading with no time at
                // all is taken as that: where nothing was known, its zeros are not a total to count from,
                // or the day the store says again would be given everything ever played.
                var saysNoTime = !items.Any(item => item.Playtime > TimeSpan.Zero);
                var renames = new List<StoreEntryRename>();
                foreach (var item in items)
                {
                    var entry = entries[item.ExternalId];
                    var read = LibraryReadings.Read(
                        item,
                        entry,
                        before.GetValueOrDefault(entry),
                        known.GetValueOrDefault(item.ExternalId),
                        takenAt,
                        snapshot.Id,
                        saysNoTime);
                    said.Add(read.Said);
                    if (read.Owned is not null)
                    {
                        owned.Add(read.Owned);
                    }

                    if (read.Rename is not null)
                    {
                        renames.Add(read.Rename);
                    }
                }

                if (renames.Count > 0)
                {
                    await catalogue.RenameAsync(renames, ct);
                }

                if (complete)
                {
                    // The whole library, and these are not in it: noted, since the earliest reading
                    // that says so, unless something more recent lists them. Nothing is concluded:
                    // the answer may be cut short and still agree with itself, so the games stay.
                    // A game its owner took out is noted the same way, and is no longer back.
                    var listed = items.Select(item => entries[item.ExternalId]).ToHashSet();
                    owned.AddRange(before.Values
                        .Where(absent => !listed.Contains(absent.StoreEntryId)
                            && absent.AsOf <= takenAt
                            && (absent.MissingSince is null || absent.MissingSince > takenAt))
                        .Select(absent => absent with { MissingSince = takenAt, RecentPlaytime = null, ListedAgainSince = null }));
                }

                await library.RecordAsync(account.Id, snapshot.Id, said, owned, ct);
                return snapshot.Id;
            },
            ct);
    }

    public async Task<LibraryPage> GetLibraryAsync(Guid ownerId, LibrarySort sort, int offset, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, Limits.LibraryPage);

        // The whole library is read and put in order here: a few thousand rows at most, and the order
        // is then the same on every database, whatever its collation.
        var games = await GamesAsync(ownerId, ct);
        games.Sort(Order(sort));
        List<OwnedGame> page = [.. games.Skip(offset).Take(limit)];

        // What the game database says, and the tags the stores' players gave, read for the games of this
        // page alone.
        return new LibraryPage(games.Count, await DescribedAsync(page, ct));
    }

    public async Task<NextGamesPage> GetNextGamesAsync(
        Guid ownerId, NextGamesFilter filter, string? wish, int offset, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, Limits.NextGamesPage);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(wish?.Length ?? 0, Wishes.MostCharacters);

        var (ranking, facts, tags, names) = await NextGamesAsync(ownerId, null, ct);
        Wish? read = string.IsNullOrWhiteSpace(wish)
            ? null
            : Wishes.Read(
                wish,
                LibraryTagNames(names, tags),
                facts.Values.SelectMany(traits => traits.Genres),
                facts.Values.SelectMany(traits => traits.Themes));
        List<RankedGame> kept = read is null
            ? [.. ranking.Games.Where(filter.Keeps)]
            :
            [
                .. ranking.Answering(read)
                    .Where(filter.Keeps)
                    .Where(ranked => read.Lengths.Count == 0 || read.Lengths.Contains(GameLengths.Of(ranked.Game.NormallySeconds))),
            ];

        // Why each is proposed, and the tags it shows, worked out for the games of this page alone. The games
        // set aside are counted whatever the filter.
        return new NextGamesPage(
            kept.Count,
            ranking.SetAside.Count,
            [
                .. kept.Skip(offset).Take(limit)
                    .Select(ranked => ranking.Reasoned(ranked) with { Game = Described(ranked.Game, facts, tags.Shown) }),
            ],
            read);
    }

    public async Task<OwnerTaste> GetTasteAsync(Guid ownerId, CancellationToken ct)
    {
        var (ranking, facts, tags, names) = await NextGamesAsync(ownerId, null, ct);
        return new OwnerTaste(
            ranking,
            names,
            LibraryTagNames(names, tags).Keys.ToHashSet(StringComparer.Ordinal),
            [.. facts.Values.SelectMany(traits => traits.Genres)],
            [.. facts.Values.SelectMany(traits => traits.Themes)]);
    }

    public async Task<IReadOnlyList<SetAsideGame>> GetSetAsideAsync(Guid ownerId, CancellationToken ct)
    {
        // Listed like they are counted: a game set aside that would no longer be proposed anyway (finished,
        // dropped, said to have no end since, or made of nothing a wish may ask for) waits for nothing.
        var marks = (await library.ListSetAsideAsync(ownerId, clock.GetUtcNow() - NextGames.SetAsideFor, ct))
            .ToDictionary(mark => mark.GameId, mark => mark.At);
        var (ranking, facts, tags, _) = await NextGamesAsync(ownerId, marks.Keys, ct);
        return
        [
            .. ranking.SetAside
                .Select(game => Described(game, facts, tags.Shown))
                .Select(game => new SetAsideGame(game, marks[game.GameId], marks[game.GameId] + NextGames.SetAsideFor))
                .OrderByDescending(aside => aside.At)
                .ThenBy(aside => aside.Game, Comparer<OwnedGame>.Create(OwnedGames.ByName)),
        ];
    }

    /// <summary>The names of the tags the library's games carry, as <see cref="NextGames.Rank"/> knows a tag and a
    /// genre or theme of the same name: a tag of the instance no game of the library carries is none.</summary>
    private static Dictionary<string, string> LibraryTagNames(IReadOnlyDictionary<string, string> names, GameStoreTags tags)
    {
        var carried = tags.Weighted.Values.SelectMany(game => game).Select(tag => tag.Key).ToHashSet(StringComparer.Ordinal);
        return names.Where(name => carried.Contains(name.Key)).ToDictionary(name => name.Key, name => name.Value, StringComparer.Ordinal);
    }

    /// <summary>An owner's next games (<see cref="NextGames.Rank"/>), with what the games of a page are described
    /// by. The taste is the whole library's: everything it is made of is read for every game.</summary>
    /// <param name="marked">The games set aside, when already read; null to read them.</param>
    private async Task<(NextGamesRanking Ranking, IReadOnlyDictionary<Guid, GameTraits> Facts, GameStoreTags Tags, IReadOnlyDictionary<string, string> Names)> NextGamesAsync(
        Guid ownerId, IEnumerable<Guid>? marked, CancellationToken ct)
    {
        var games = await GamesAsync(ownerId, ct);
        Guid[] ids = [.. games.Select(game => game.GameId)];
        var facts = await catalogue.FindGameTraitsAsync(ids, ct);
        // The tags, read once: their weights make the taste, and the page's games show theirs.
        var tags = await catalogue.FindStoreTagsAndWeightsAsync(ids, ct);
        // A tag and a genre or theme of the game database are told the same by their English names.
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var tag in await catalogue.ListStoreTagNamesAsync(ct))
        {
            if (tag.Names.TryGetValue("en", out var english))
            {
                names[tag.Key] = english;
            }
        }

        // The tags a game shows are given to the games of the page alone, below: the taste takes the weights.
        List<OwnedGame> owned = [.. games.Select(game => Described(game, facts, NoTags))];

        var inLibrary = ids.ToHashSet();
        marked ??= (await library.ListSetAsideAsync(ownerId, clock.GetUtcNow() - NextGames.SetAsideFor, ct)).Select(mark => mark.GameId);
        return (NextGames.Rank(owned, tags.Weighted, names, marked.Where(inLibrary.Contains).ToHashSet()), facts, tags, names);
    }

    /// <summary>No game's tags: for games described for a reckoning, not to be shown.</summary>
    private static readonly IReadOnlyDictionary<Guid, IReadOnlyList<string>> NoTags = new Dictionary<Guid, IReadOnlyList<string>>();

    /// <summary>The games as the library answers them (<see cref="Described"/>), in their order: what the game
    /// database says and the tags the stores' players gave, read for these games alone.</summary>
    private async Task<List<OwnedGame>> DescribedAsync(IReadOnlyList<OwnedGame> games, CancellationToken ct) =>
        await DescribedAsync(games, await catalogue.FindGameTraitsAsync([.. games.Select(game => game.GameId)], ct), ct);

    /// <inheritdoc cref="DescribedAsync(IReadOnlyList{OwnedGame}, CancellationToken)"/>
    /// <param name="facts">What the game database says, already read for these games or more.</param>
    private async Task<List<OwnedGame>> DescribedAsync(
        IReadOnlyList<OwnedGame> games, IReadOnlyDictionary<Guid, GameTraits> facts, CancellationToken ct)
    {
        if (games.Count == 0)
        {
            return [];
        }

        var tags = await catalogue.FindStoreTagsAsync([.. games.Select(game => game.GameId)], ct);
        return [.. games.Select(game => Described(game, facts, tags))];
    }

    /// <summary>A game with what the game database says of it and the tags its stores' players gave, as the
    /// library answers it.</summary>
    private static OwnedGame Described(
        OwnedGame game, IReadOnlyDictionary<Guid, GameTraits> facts, IReadOnlyDictionary<Guid, IReadOnlyList<string>> tags) =>
        (facts.GetValueOrDefault(game.GameId) is { } said
            ? game with { Genres = said.Genres, Themes = said.Themes, NormallySeconds = said.NormallySeconds }
            : game with { Genres = [], Themes = [] }) with
        { StoreTags = tags.GetValueOrDefault(game.GameId) ?? [] };

    public async Task<IReadOnlyList<OwnedGame>> GetMaybeFinishedAsync(Guid ownerId, CancellationToken ct)
    {
        var games = await GamesAsync(ownerId, ct);

        // A game never launched has no time to compare: the game database is asked of the others alone.
        var launched = games.Where(OwnedGames.Launched).ToList();
        var facts = await catalogue.FindGameTraitsAsync([.. launched.Select(game => game.GameId)], ct);
        var offered = launched
            .Select(game => game with { NormallySeconds = facts.GetValueOrDefault(game.GameId)?.NormallySeconds })
            .Where(MaybeFinished.Offers)
            .ToList();
        offered.Sort(Order(LibrarySort.LastPlayed));
        return await DescribedAsync(offered, facts, ct);
    }

    public async Task<LibraryStats> GetStatsAsync(Guid ownerId, CancellationToken ct)
    {
        // Counts alone: no cover is shown, so none chosen is looked for.
        var games = OwnedGames.Of(await library.ListAsync(ownerId, ct), sources, clock.GetUtcNow());
        var entries = games.SelectMany(game => game.Entries).ToList();
        var launched = games.Count(OwnedGames.Launched);
        return new LibraryStats(
            games.Count,
            launched,
            games.Count - launched,
            games.Count(game => game.Entries.All(entry => entry.MissingSince is not null)),
            OwnedGames.Sum(games.Select(game => game.Playtime)),
            OwnedGames.Sum(games.Select(game => game.RecentPlaytime)),
            games.Count(game => game.RecentPlaytime > TimeSpan.Zero),
            entries.Count > 0 ? entries.Min(entry => entry.FirstSeenAt) : null);
    }

    public async Task<LibraryHistory> GetHistoryAsync(Guid ownerId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var played = await library.ListPlayedAsync(ownerId, gameId: null, from, to, ct);
        return new LibraryHistory(
            await library.FindFirstSeenAsync(ownerId, ct),
            [
                .. played
                    .GroupBy(day => day.Date)
                    .OrderBy(day => day.Key)
                    .Select(day => new HistoryDay(
                        day.Key,
                        [
                            // An order that does not change from one answer to the next.
                            .. day.OrderByDescending(game => game.Playtime)
                                .ThenBy(game => game.GameId)
                                .Select(game => new PlayedGame(game.GameId, game.Playtime)),
                        ])),
            ]);
    }

    public Task RemoveGameAsync(Guid ownerId, Guid gameId, CancellationToken ct) =>
        unitOfWork.RunAsync(
            async () =>
            {
                // Under the lock a reading takes: what the store last said is settled while this decides.
                var inLibrary = (await library.FindGameOwnershipsAsync(ownerId, gameId, ct))
                    .Where(owned => owned.Ownership.UnlistedSince is null)
                    .ToList();
                if (inLibrary.Count == 0)
                {
                    throw new GamesException(GamesError.NotInLibrary);
                }

                var missing = inLibrary.Where(owned => owned.Ownership.MissingSince is not null).ToList();
                if (missing.Count == 0)
                {
                    throw new GamesException(GamesError.StillListed);
                }

                var now = clock.GetUtcNow();
                await library.SaveAsync(
                    [.. missing.Select(owned => owned with { Ownership = owned.Ownership with { UnlistedSince = now, RecentPlaytime = null } })],
                    ct);
            },
            ct);

    public Task RestoreGameAsync(Guid ownerId, Guid gameId, CancellationToken ct) =>
        unitOfWork.RunAsync(
            async () =>
            {
                var removed = await RemovedAsync(ownerId, gameId, ct);
                await library.SaveAsync(
                    [
                        .. removed.Select(owned => owned with
                        {
                            Ownership = owned.Ownership with { UnlistedSince = null, ListedAgainSince = null, NoticeDismissedAt = null },
                        }),
                    ],
                    ct);
            },
            ct);

    public Task DismissReturnAsync(Guid ownerId, Guid gameId, CancellationToken ct) =>
        unitOfWork.RunAsync(
            async () =>
            {
                var removed = await RemovedAsync(ownerId, gameId, ct);
                var back = removed.Where(owned => owned.Ownership.ListedAgainSince is not null).ToList();
                if (back.Count == 0)
                {
                    throw new GamesException(GamesError.NotBack);
                }

                // Already dismissed, and nothing back since: no notice is shown, and none is
                // silenced ahead of time for an entry that is not back.
                if (back.TrueForAll(owned => owned.Ownership.NoticeDismissedAt is not null))
                {
                    return;
                }

                // The notice is the game's: every entry taken out, or one a store lists later
                // would raise it again.
                var now = clock.GetUtcNow();
                await library.SaveAsync(
                    [
                        .. removed.Where(owned => owned.Ownership.NoticeDismissedAt is null)
                            .Select(owned => owned with { Ownership = owned.Ownership with { NoticeDismissedAt = now } }),
                    ],
                    ct);
            },
            ct);

    public async Task<IReadOnlyList<RemovedGame>> GetRemovedAsync(Guid ownerId, CancellationToken ct)
    {
        var games = RemovedGames.Of(await library.ListRemovedAsync(ownerId, gameId: null, ct));
        games.Sort((a, b) => OwnedGames.Named((a.Name, a.GameId), (b.Name, b.GameId)));
        return games;
    }

    /// <summary>What an owner took out of a game.</summary>
    /// <exception cref="GamesException"><see cref="GamesError.NotRemoved"/>.</exception>
    private async Task<List<AccountOwnership>> RemovedAsync(Guid ownerId, Guid gameId, CancellationToken ct)
    {
        var removed = (await library.FindGameOwnershipsAsync(ownerId, gameId, ct))
            .Where(owned => owned.Ownership.UnlistedSince is not null)
            .ToList();
        return removed.Count > 0 ? removed : throw new GamesException(GamesError.NotRemoved);
    }

    /// <summary>An owner's library, a game once however many entries it is owned through, each with
    /// the cover its owner chose while it still is one, as the game's page says it.</summary>
    private async Task<List<OwnedGame>> GamesAsync(Guid ownerId, CancellationToken ct) =>
        await catalogue.WithChosenCoversAsync(
            OwnedGames.Of(await library.ListAsync(ownerId, ct), sources, clock.GetUtcNow()), gameData.Source, ct);

    /// <summary>The order of a library. What cannot be placed comes last, and two games the order does
    /// not tell apart come by name, then by id: a page never depends on chance.</summary>
    private static Comparison<OwnedGame> Order(LibrarySort sort)
    {
        static int Then(int order, OwnedGame a, OwnedGame b) => order != 0 ? order : OwnedGames.ByName(a, b);

        return sort switch
        {
            LibrarySort.Playtime => (a, b) => Then(Descending(a.Playtime, b.Playtime), a, b),
            LibrarySort.LastPlayed => (a, b) => Then(Descending(a.LastPlayedAt, b.LastPlayedAt), a, b),
            _ => OwnedGames.ByName,
        };
    }

    /// <summary>The greatest first, and what is not known last.</summary>
    private static int Descending<T>(T? a, T? b)
        where T : struct, IComparable<T> =>
        (a, b) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            _ => b.Value.CompareTo(a.Value),
        };

    /// <summary>The items of a reading, checked, one per store id: the last one listed wins.</summary>
    private static List<OwnedItem> Items(LibraryReading reading)
    {
        var items = new Dictionary<string, OwnedItem>(StringComparer.Ordinal);
        foreach (var item in reading.Items)
        {
            CheckLength(item.ExternalId, Limits.ExternalId, nameof(reading));
            if (item.Playtime < TimeSpan.Zero || item.RecentPlaytime < TimeSpan.Zero)
            {
                throw new ArgumentException($"the game {item.ExternalId} has a negative playtime", nameof(reading));
            }

            items[item.ExternalId] = item with
            {
                Name = Clean(item.Name, Limits.Name),
                LastPlayedAt = item.LastPlayedAt?.ToUniversalTime(),
            };
        }

        return [.. items.Values];
    }

    /// <summary>A source is named in lower-case letters, digits and hyphens, the same everywhere.</summary>
    private static void CheckSource(string source)
    {
        CheckLength(source, Limits.Source, nameof(source));
        if (!source.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
        {
            throw new ArgumentException("a source is named in lower-case letters, digits and hyphens", nameof(source));
        }
    }

    private static void CheckLength(string value, int max, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max)
        {
            throw new ArgumentException($"expected 1 to {max} characters", parameter);
        }
    }

    /// <summary>A name as it is kept: without the control characters a source may let through (the
    /// database refuses some of them, and none is part of a name), trimmed, cut to the size of its
    /// column, and null when blank.</summary>
    internal static string? Clean(string? name, int max)
    {
        if (name is not null && name.Any(char.IsControl))
        {
            name = string.Concat(name.Where(c => !char.IsControl(c)));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        return Texts.Cut(trimmed, max);
    }
}
