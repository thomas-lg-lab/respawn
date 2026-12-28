using Respawn.Games.Ports;

namespace Respawn.Games.Services;

/// <summary>The reading of the stores' wishlists. A connector reads; what a wishlist becomes, and when one
/// is asked for, is decided here.</summary>
public sealed class WishlistService(
    IUnitOfWork unitOfWork,
    ILinkedAccountStore linkedAccounts,
    ICredentialStore credentials,
    ISnapshotStore snapshots,
    ICatalogue catalogue,
    IWishlistStore wishlists,
    IPriceStore prices,
    PriceOptions priceOptions,
    IEnumerable<IWishlistSource> sources,
    WishlistGate gate,
    TimeProvider clock) : IWishlistService
{
    public async Task<IReadOnlyList<Guid>> GetDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = SyncSchedule.DayOf(now);
        var readAt = await wishlists.ListReadAtAsync(ct);
        return (await linkedAccounts.ListAllAsync(ct))
            .ReadableBy(sources.Select(source => source.Source))
            .Where(account => !(readAt.GetValueOrDefault(account.Id) >= today)
                && !(gate.TriedAt(account.Id) > now - WishlistSchedule.RetryAfter))
            .InReadingOrder();
    }

    public async Task<WishlistImport?> ReadAsync(Guid linkedAccountId, CancellationToken ct)
    {
        if (await linkedAccounts.FindByIdAsync(linkedAccountId, ct) is not { } account
            || sources.FirstOrDefault(source => source.Source == account.Source) is not { } source)
        {
            return null;
        }

        using var turn = gate.TryBegin(account.Id, account.Id, clock.GetUtcNow(), WishlistSchedule.RetryAfter);
        if (turn is null)
        {
            return null;
        }

        WishlistReading reading;
        try
        {
            string? credential;
            try
            {
                credential = await credentials.FindAsync(account.Id, ct);
            }
            catch (CredentialException ex)
            {
                return new WishlistImport(null, SourceError.NotConfigured, "the key given on this account cannot be read: " + ex.Message);
            }

            reading = await source.ReadWishlistAsync(account.ExternalId, credential, ct);
        }
        catch (SourceException ex)
        {
            return new WishlistImport(null, ex.Error, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new WishlistImport(null, SourceError.Unreadable, "the connector does not take this account: " + ex.Message);
        }

        try
        {
            var items = Items(reading);
            await RecordAsync(account, reading, items, ct);
            gate.Forget(account.Id);
            return new WishlistImport(items.Count);
        }
        catch (ArgumentException ex)
        {
            return new WishlistImport(null, SourceError.Unreadable, "the wishlist could not be recorded: " + ex.Message);
        }
        catch (GamesException ex) when (ex.Error == GamesError.UnknownLinkedAccount)
        {
            // Unlinked while it was read: nothing of it is kept.
            return null;
        }
    }

    public async Task<WishlistPage> GetAsync(Guid ownerId, int offset, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, Limits.WishlistPage);

        // The whole wishlist is read and put in order here, as a library is: a few thousand rows at most,
        // and the order is then the same on every database, whatever its collation.
        var wishlist = await wishlists.ListAsync(ownerId, ct);
        WishedGame[] page =
        [
            .. wishlist.Games
                .OrderBy(game => game.Priority == 0)
                .ThenBy(game => game.Priority)
                .ThenByDescending(game => game.AddedAt)
                .ThenBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(game => game.GameId)
                .Skip(offset)
                .Take(limit),
        ];
        var country = await PriceService.CountryOfAsync(prices, priceOptions, ownerId, ct);
        var pagePrices = page.Length == 0
            ? new Dictionary<Guid, GamePrice>()
            : await prices.ListForGamesAsync([.. page.Select(game => game.GameId)], country.Country, ct);
        return new WishlistPage(wishlist.Games.Count, page, wishlist.ReadAt, country, pagePrices);
    }

    private Task RecordAsync(LinkedAccount account, WishlistReading reading, IReadOnlyList<WishedItem> items, CancellationToken ct) =>
        unitOfWork.RunAsync(
            async () =>
            {
                // Under the lock unlinking takes: the account is there, or nothing is kept.
                if (await linkedAccounts.FindByIdAsync(account.Id, ct) is null)
                {
                    throw new GamesException(GamesError.UnknownLinkedAccount);
                }

                var now = clock.GetUtcNow();
                var snapshot = new RawSnapshot(
                    Guid.CreateVersion7(), account.Source, reading.Kind, reading.TakenAt.ToUniversalTime(), now, account.Id, reading.Payload, Complete: true);
                await snapshots.AddAsync(snapshot, ct);
                foreach (var answer in reading.NameAnswers)
                {
                    await snapshots.AddAsync(
                        new RawSnapshot(Guid.CreateVersion7(), account.Source, answer.Kind, answer.TakenAt.ToUniversalTime(), now, null, answer.Payload),
                        ct);
                }

                var (known, entries) = await catalogue.EnsureAsync(account.Source, [.. items.Select(item => (item.ExternalId, item.Name))], now, ct);

                // A game the catalogue has with no name takes the one the store gives here; one already
                // named keeps its name, which the library's readings own.
                StoreEntryRename[] named =
                [
                    .. items
                        .Where(item => item.Name is not null && known.TryGetValue(item.ExternalId, out var entry) && entry.Name is null)
                        .Select(item => new StoreEntryRename(known[item.ExternalId].Id, item.Name!)),
                ];
                if (named.Length > 0)
                {
                    await catalogue.RenameAsync(named, ct);
                }

                await wishlists.RecordAsync(
                    account.Id,
                    snapshot.Id,
                    snapshot.TakenAt,
                    [.. items.Select(item => new WishedEntry(entries[item.ExternalId], item.Priority, item.AddedAt))],
                    ct);
            },
            ct);

    /// <summary>The games of a reading, checked and cleaned: one item per game (the first said wins),
    /// nothing negative, and names as they are kept.</summary>
    private static List<WishedItem> Items(WishlistReading reading)
    {
        if (reading.Kind.Length is 0 or > Limits.SnapshotKind)
        {
            throw new ArgumentException($"expected a kind of 1 to {Limits.SnapshotKind} characters", nameof(reading));
        }

        var items = new Dictionary<string, WishedItem>(StringComparer.Ordinal);
        foreach (var item in reading.Items)
        {
            if (string.IsNullOrWhiteSpace(item.ExternalId) || item.ExternalId.Length > Limits.ExternalId)
            {
                throw new ArgumentException($"expected a game id of 1 to {Limits.ExternalId} characters", nameof(reading));
            }

            if (item.Priority < 0)
            {
                throw new ArgumentException($"the game {item.ExternalId} has a negative priority", nameof(reading));
            }

            items.TryAdd(item.ExternalId, item with { Name = LibraryService.Clean(item.Name, Limits.Name) });
        }

        return [.. items.Values];
    }
}
