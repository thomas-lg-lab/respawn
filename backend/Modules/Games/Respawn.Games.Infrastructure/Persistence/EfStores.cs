using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Respawn.Games.Ports;

namespace Respawn.Games.Infrastructure.Persistence;

internal sealed class EfUnitOfWork(GamesDbContext db) : IUnitOfWork
{
    /// <summary>The advisory lock every write to the catalogue takes; any number, as long as it is
    /// always this one and no other module's.</summary>
    internal const long CatalogueLock = 7306;

    public Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct) =>
        // Inside another run already: its transaction, its lock, and its retries.
        db.Database.CurrentTransaction is not null
            ? work()
            : RunInTransactionAsync(work, ct);

    private Task<T> RunInTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        // The last attempt's transaction, and what its work returned, for when the connection is lost
        // at its commit: PostgreSQL may have committed it all the same.
        var attempt = (Id: (long?)null, Result: default(T)!);

        // The context retries on a lost connection (GamesDbContext.Configure), which EF only allows for a
        // transaction when the whole of it can be run again: hence the delegate.
        return db.Database.CreateExecutionStrategy().ExecuteAsync(
            work,
            async (_, run, token) =>
            {
                attempt = (null, default!);
                db.ChangeTracker.Clear(); // nothing of an attempt that failed half-way
                await using var transaction = await db.Database.BeginTransactionAsync(token);
                // The lock is released by PostgreSQL itself when the transaction ends, committed or not.
                // The transaction's id is what asks it, after a commit whose answer was lost, whether it
                // was committed.
                var id = await db.Database
                    .SqlQuery<long>($"SELECT pg_current_xact_id()::text::bigint AS \"Value\" FROM pg_advisory_xact_lock({CatalogueLock})")
                    .SingleAsync(token);
                var result = await run();
                attempt = (id, result);
                await transaction.CommitAsync(token);
                return result;
            },
            async (_, _, token) =>
            {
                // Whether the last attempt was committed after all: run again, its work would keep what
                // it wrote twice, or find gone what it removed.
                if (attempt.Id is not { } id)
                {
                    return new ExecutionResult<T>(false, default!);
                }

                // Asked once the catalogue's lock is free: the attempt holds it until it ends, so a
                // commit still under way on the server is waited for rather than read as "in progress",
                // which would run the work again once it lands. The statement is a transaction of its
                // own, and lets the lock go when it ends.
                var status = await db.Database
                    .SqlQuery<string?>($"SELECT pg_xact_status({id}::text::xid8) AS \"Value\" FROM pg_advisory_xact_lock({CatalogueLock})")
                    .SingleAsync(token);
                return new ExecutionResult<T>(status == "committed", attempt.Result);
            },
            ct);
    }
}

internal sealed class EfLinkedAccountStore(GamesDbContext db) : ILinkedAccountStore
{
    public async Task<LinkedAccount?> FindAsync(string source, string externalId, CancellationToken ct) =>
        await Accounts(db.LinkedAccounts.Where(a => a.Source == source && a.ExternalId == externalId)).FirstOrDefaultAsync(ct);

    public async Task<LinkedAccount?> FindByIdAsync(Guid id, CancellationToken ct) =>
        await Accounts(db.LinkedAccounts.Where(a => a.Id == id)).FirstOrDefaultAsync(ct);

    public async Task AddAsync(LinkedAccount account, CancellationToken ct)
    {
        db.LinkedAccounts.Add(new LinkedAccountRow
        {
            Id = account.Id,
            OwnerId = account.OwnerId,
            Source = account.Source,
            ExternalId = account.ExternalId,
            DisplayName = account.DisplayName,
            LinkedAt = account.LinkedAt,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<LinkedAccount>> ListAsync(Guid ownerId, CancellationToken ct) =>
        await Accounts(db.LinkedAccounts.Where(a => a.OwnerId == ownerId)).ToListAsync(ct);

    public async Task<IReadOnlyList<LinkedAccount>> ListAllAsync(CancellationToken ct) =>
        await Accounts(db.LinkedAccounts).ToListAsync(ct);

    public async Task RemoveAsync(Guid id, CancellationToken ct)
    {
        // In the order the foreign keys allow: what points to a snapshot before the snapshots, and
        // the account last. Nothing here is deleted along with something else by the database.
        await db.SyncRuns.Where(r => r.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.MonthlyPlaytime.Where(m => m.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.YearReviews.Where(r => r.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.Wishes.Where(w => w.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.WishlistReads.Where(r => r.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.Ownerships.Where(o => o.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.PlaytimeGains.Where(g => g.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.Observations
            .Where(o => db.RawSnapshots.Any(s => s.Id == o.SnapshotId && s.LinkedAccountId == id))
            .ExecuteDeleteAsync(ct);
        await db.RawSnapshots.Where(s => s.LinkedAccountId == id).ExecuteDeleteAsync(ct);
        await db.LinkedAccounts.Where(a => a.Id == id).ExecuteDeleteAsync(ct);
    }

    /// <summary>Linked accounts as the core knows them. Whether a key was given is asked of the database:
    /// the sealed key itself is only read when a sync opens it.</summary>
    private static IQueryable<LinkedAccount> Accounts(IQueryable<LinkedAccountRow> rows) =>
        rows.AsNoTracking().Select(row => new LinkedAccount(
            row.Id, row.OwnerId, row.Source, row.ExternalId, row.DisplayName, row.LinkedAt, row.Credential != null));
}

internal sealed class EfSnapshotStore(GamesDbContext db) : ISnapshotStore
{
    public async Task AddAsync(RawSnapshot snapshot, CancellationToken ct)
    {
        db.RawSnapshots.Add(new RawSnapshotRow
        {
            Id = snapshot.Id,
            Source = snapshot.Source,
            Kind = snapshot.Kind,
            TakenAt = snapshot.TakenAt,
            RecordedAt = snapshot.RecordedAt,
            LinkedAccountId = snapshot.LinkedAccountId,
            Complete = snapshot.Complete,
            Payload = snapshot.Payload,
        });
        await db.SaveChangesAsync(ct);
    }

    public Task<bool> AnyInstanceAnswerBeforeAsync(DateTimeOffset before, CancellationToken ct) =>
        Expired(before).AnyAsync(ct);

    /// <summary>On the index of the snapshots by linked account and date, one statement per batch. What a
    /// table points to is never removed: nothing does today, and a delete refused by a foreign key would
    /// fail every turn.</summary>
    public Task<int> RemoveInstanceAnswersBeforeAsync(DateTimeOffset before, int limit, CancellationToken ct) =>
        Expired(before)
            .OrderBy(s => s.TakenAt)
            .ThenBy(s => s.Id)
            .Take(limit)
            .ExecuteDeleteAsync(ct);

    private IQueryable<RawSnapshotRow> Expired(DateTimeOffset before) =>
        db.RawSnapshots.Where(s => s.LinkedAccountId == null && s.TakenAt < before
            && !db.Observations.Any(o => o.SnapshotId == s.Id)
            && !db.PlaytimeGains.Any(g => g.SnapshotId == s.Id)
            && !db.Ownerships.Any(o => o.SnapshotId == s.Id)
            && !db.SyncRuns.Any(r => r.SnapshotId == s.Id)
            && !db.YearReviews.Any(r => r.SnapshotId == s.Id)
            && !db.WishlistReads.Any(r => r.SnapshotId == s.Id)
            && !db.MonthlyPlaytime.Any(m => m.SnapshotId == s.Id));
}

internal sealed class EfSyncRunStore(GamesDbContext db) : ISyncRunStore
{
    public async Task AddAsync(SyncRun run, CancellationToken ct)
    {
        db.SyncRuns.Add(new SyncRunRow
        {
            Id = run.Id,
            LinkedAccountId = run.LinkedAccountId,
            Trigger = SyncWords.Of(run.Trigger),
            StartedAt = run.StartedAt,
            FinishedAt = run.FinishedAt,
            Outcome = SyncWords.Of(run.Outcome),
            Error = run.Error is { } error ? SyncWords.Of(error) : null,
            Detail = run.Detail,
            SnapshotId = run.SnapshotId,
            OwnCredential = run.OwnCredential,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SyncRun>> ListSinceAsync(DateTimeOffset since, CancellationToken ct) =>
        [.. (await db.SyncRuns.AsNoTracking().Where(r => r.StartedAt >= since).ToListAsync(ct)).Select(ToRun)];

    public Task<SyncRun?> FindLatestAsync(Guid linkedAccountId, CancellationToken ct) =>
        LatestAsync(db.SyncRuns.Where(r => r.LinkedAccountId == linkedAccountId), ct);

    public async Task<IReadOnlyDictionary<Guid, LatestRuns>> FindLatestAsync(IReadOnlyCollection<Guid> linkedAccountIds, CancellationToken ct)
    {
        // One query; each account's two runs come from an index, however many runs it has.
        Guid[] ids = [.. linkedAccountIds];
        var succeeded = SyncWords.Of(SyncOutcome.Succeeded);
        var latest = await db.LinkedAccounts.AsNoTracking()
            .Where(account => ids.Contains(account.Id))
            .Select(account => new
            {
                account.Id,
                Last = db.SyncRuns
                    .Where(r => r.LinkedAccountId == account.Id)
                    .OrderByDescending(r => r.StartedAt)
                    .ThenByDescending(r => r.Id)
                    .FirstOrDefault(),
                LastSucceeded = db.SyncRuns
                    .Where(r => r.LinkedAccountId == account.Id && r.Outcome == succeeded)
                    .OrderByDescending(r => r.StartedAt)
                    .ThenByDescending(r => r.Id)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);
        return latest.ToDictionary(
            runs => runs.Id,
            runs => new LatestRuns(
                runs.Last is { } last ? ToRun(last) : null,
                runs.LastSucceeded is { } success ? ToRun(success) : null));
    }

    private static async Task<SyncRun?> LatestAsync(IQueryable<SyncRunRow> runs, CancellationToken ct) =>
        await runs.AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct) is { } row
            ? ToRun(row)
            : null;

    private static SyncRun ToRun(SyncRunRow row) =>
        new(
            row.Id,
            row.LinkedAccountId,
            SyncWords.Trigger(row.Trigger),
            row.StartedAt,
            row.FinishedAt,
            SyncWords.Outcome(row.Outcome),
            row.Error is { } error ? SyncWords.Error(error) : null,
            row.Detail,
            row.SnapshotId,
            row.OwnCredential);
}

/// <summary>The words a sync run is stored in: the table's own, which a renamed enum must not change.</summary>
internal static class SyncWords
{
    public const int MaxLength = 32;

    public static string Of(SyncTrigger trigger) => trigger switch
    {
        SyncTrigger.Scheduled => "scheduled",
        SyncTrigger.Manual => "manual",
        _ => throw new ArgumentOutOfRangeException(nameof(trigger), trigger, null),
    };

    public static string Of(SyncOutcome outcome) => outcome switch
    {
        SyncOutcome.Succeeded => "succeeded",
        SyncOutcome.NothingVisible => "nothing_visible",
        SyncOutcome.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };

    public static string Of(SourceError error) => error switch
    {
        SourceError.NotConfigured => "not_configured",
        SourceError.Refused => "refused",
        SourceError.Unavailable => "unavailable",
        SourceError.Unreadable => "unreadable",
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };

    public static SyncTrigger Trigger(string word) => word switch
    {
        "scheduled" => SyncTrigger.Scheduled,
        "manual" => SyncTrigger.Manual,
        _ => throw new InvalidOperationException($"not a sync trigger: {word}"),
    };

    public static SyncOutcome Outcome(string word) => word switch
    {
        "succeeded" => SyncOutcome.Succeeded,
        "nothing_visible" => SyncOutcome.NothingVisible,
        "failed" => SyncOutcome.Failed,
        _ => throw new InvalidOperationException($"not a sync outcome: {word}"),
    };

    public static SourceError Error(string word) => word switch
    {
        "not_configured" => SourceError.NotConfigured,
        "refused" => SourceError.Refused,
        "unavailable" => SourceError.Unavailable,
        "unreadable" => SourceError.Unreadable,
        _ => throw new InvalidOperationException($"not a sync error: {word}"),
    };
}

internal sealed class EfCatalogue(GamesDbContext db) : ICatalogue
{
    public async Task<IReadOnlyDictionary<string, StoreEntry>> FindStoreEntriesAsync(
        string source, IReadOnlyCollection<string> externalIds, CancellationToken ct)
    {
        string[] ids = [.. externalIds];
        return await db.StoreEntries.AsNoTracking()
            .Where(e => e.Source == source && ids.Contains(e.ExternalId))
            .ToDictionaryAsync(e => e.ExternalId, e => new StoreEntry(e.Id, e.Name), StringComparer.Ordinal, ct);
    }

    public async Task AddAsync(IReadOnlyCollection<NewStoreEntry> entries, DateTimeOffset at, CancellationToken ct)
    {
        foreach (var entry in entries)
        {
            db.Games.Add(new GameRow { Id = entry.GameId, Name = entry.Name, NameSourceEntryId = entry.Id, CreatedAt = at });
            db.StoreEntries.Add(new StoreEntryRow
            {
                Id = entry.Id,
                GameId = entry.GameId,
                Source = entry.Source,
                ExternalId = entry.ExternalId,
                Name = entry.Name,
                CreatedAt = at,
            });
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task RenameAsync(IReadOnlyCollection<StoreEntryRename> renames, CancellationToken ct)
    {
        Guid[] ids = [.. renames.Select(rename => rename.Id)];
        var entries = await db.StoreEntries.Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        Guid[] gameIds = [.. entries.Values.Select(e => e.GameId).Distinct()];
        var games = await db.Games.Where(g => gameIds.Contains(g.Id) && g.NameSourceEntryId != null).ToDictionaryAsync(g => g.Id, ct);
        foreach (var rename in renames)
        {
            var entry = entries[rename.Id];
            entry.Name = rename.Name;
            // The record follows the entry it took its name from, and that one only. After a merge the
            // other entries that point to it are renamed alone, even when they bore the same name.
            if (games.TryGetValue(entry.GameId, out var game) && game.NameSourceEntryId == entry.Id)
            {
                game.Name = rename.Name;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<CatalogueGame?> FindGameAsync(Guid gameId, CancellationToken ct)
    {
        var game = await db.Games.AsNoTracking().Where(g => g.Id == gameId).Select(g => new { g.Name }).FirstOrDefaultAsync(ct);
        if (game is null)
        {
            return null;
        }

        var entries = await db.StoreEntries.AsNoTracking().Where(e => e.GameId == gameId)
            .Select(e => new { e.Id, e.Source, e.ExternalId, e.SteamOs })
            .ToListAsync(ct);
        return new CatalogueGame(
            gameId,
            game.Name,
            [
                // The order FindSteamOsSupportAsync picks a game's rating by: the page reads the first rated store.
                .. entries.OrderBy(e => e.Source, StringComparer.Ordinal).ThenBy(e => e.Id)
                    .Select(e => new GameStore(e.Id, e.Source, e.ExternalId, e.SteamOs is { } word ? SteamOsWords.ToSupport(word) : null)),
            ]);
    }

    public Task<bool> HasGameAsync(Guid gameId, CancellationToken ct) => db.Games.AnyAsync(g => g.Id == gameId, ct);

    public async Task<IReadOnlyDictionary<Guid, GameFacts>> FindGameFactsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct)
    {
        Guid[] ids = [.. gameIds];
        var rows = await (
            from e in db.StoreEntries.AsNoTracking().Where(e => ids.Contains(e.GameId))
            join g in db.IgdbGames.AsNoTracking() on e.IgdbId equals (long?)g.IgdbId
            select new { e.GameId, e.Source, EntryId = e.Id, Game = g })
            .ToListAsync(ct);

        // The first entry the database knows, in the order the covers are looked for: one entry's
        // answer whole, never fields mixed from two.
        return rows
            .GroupBy(row => row.GameId)
            .ToDictionary(
                game => game.Key,
                game => Facts(game.OrderBy(row => row.Source, StringComparer.Ordinal).ThenBy(row => row.EntryId).First().Game));
    }

    public async Task<IReadOnlyDictionary<Guid, GameTraits>> FindGameTraitsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct)
    {
        Guid[] ids = [.. gameIds];
        var rows = await (
            from e in db.StoreEntries.AsNoTracking().Where(e => ids.Contains(e.GameId))
            join g in db.IgdbGames.AsNoTracking() on e.IgdbId equals (long?)g.IgdbId
            select new { e.GameId, e.Source, EntryId = e.Id, g.Genres, g.Themes, g.NormallySeconds })
            .ToListAsync(ct);

        // The same entry as the facts: the two never say a game differently.
        return rows
            .GroupBy(row => row.GameId)
            .ToDictionary(
                game => game.Key,
                game =>
                {
                    var first = game.OrderBy(row => row.Source, StringComparer.Ordinal).ThenBy(row => row.EntryId).First();
                    return new GameTraits(first.Genres, first.Themes, first.NormallySeconds > 0 ? first.NormallySeconds : null);
                });
    }

    private static GameFacts Facts(IgdbGameRow game)
    {
        // A duration of nothing says nothing: kept as it came, never shown as a pace.
        int? hastily = Said(game.HastilySeconds), normally = Said(game.NormallySeconds), completely = Said(game.CompletelySeconds);
        return new(
            game.IgdbId.ToString(CultureInfo.InvariantCulture),
            game.Name,
            game.Slug,
            game.Url,
            game.CoverImageId,
            game.Genres,
            game.Themes,
            game.Summary,
            hastily is null && normally is null && completely is null
                ? null
                : new TimeToBeat(hastily, normally, completely, game.TimeToBeatCount),
            game.ReleasedOn,
            [.. game.Similar.Select(id => id.ToString(CultureInfo.InvariantCulture))],
            game.ArtworkImageId);

        static int? Said(int? seconds) => seconds > 0 ? seconds : null;
    }

    public async Task<GameDataCover> FindGameDataCoverAsync(Guid gameId, string kind, CancellationToken ct)
    {
        var entries = await GameDataEntries(gameId).ToListAsync(ct);
        var hero = kind == ImageKinds.Hero;
        return new GameDataCover(
            First(entries, hero ? e => e.ArtworkImageId : e => e.CoverImageId),
            entries.All(e => e.IgdbAskedAt != null && (!hero || e.ArtworksRead)),
            entries.SelectMany(e => new[] { e.IgdbAskedAt, e.ReadAt }).Max());
    }

    public async Task<IReadOnlyDictionary<Guid, CoverOrigins>> FindCoverOriginsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct)
    {
        Guid[] ids = [.. gameIds];
        var rows = await (
            from e in db.StoreEntries.AsNoTracking().Where(e => ids.Contains(e.GameId))
            join g in db.IgdbGames.AsNoTracking() on e.IgdbId equals (long?)g.IgdbId into said
            from g in said.DefaultIfEmpty()
            select new { e.GameId, e.Source, HasPath = e.CoverPath != null, e.CoverAskedAt, HasData = g != null && g.CoverImageId != null })
            .ToListAsync(ct);
        var shown = await db.Images.AsNoTracking()
            .Where(i => ids.Contains(i.GameId) && i.Kind == ImageKinds.Cover && i.Slot == ImageSlots.Own)
            .Select(i => new { i.GameId, Shown = new ShownCover(i.Source, i.CheckedAt) })
            .ToDictionaryAsync(i => i.GameId, i => i.Shown, ct);
        return rows.GroupBy(row => row.GameId).ToDictionary(
            game => game.Key,
            game => new CoverOrigins(
                [.. game.Where(row => row.HasPath).Select(row => new StoreCoverSaid(row.Source, row.CoverAskedAt))],
                game.Any(row => row.HasData),
                shown.GetValueOrDefault(game.Key)));
    }

    public async Task<bool> HasHeroAsync(Guid gameId, CancellationToken ct) =>
        await db.Images.AnyAsync(i => i.GameId == gameId && i.Kind == ImageKinds.Hero && i.Slot == ImageSlots.Own, ct)
        || await (
            from e in db.StoreEntries.AsNoTracking().Where(e => e.GameId == gameId)
            join g in db.IgdbGames.AsNoTracking() on e.IgdbId equals (long?)g.IgdbId into said
            from g in said.DefaultIfEmpty()
            where e.HeroPath != null || (g != null && g.ArtworkImageId != null)
            select e.Id).AnyAsync(ct);

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindGamesOfGameDataAsync(IReadOnlyCollection<string> gameDataIds, CancellationToken ct)
    {
        long[] ids = [.. gameDataIds.Select(IgdbNumber).OfType<long>().Distinct()];
        if (ids.Length == 0)
        {
            return new Dictionary<string, IReadOnlyList<Guid>>();
        }

        var rows = await db.StoreEntries.AsNoTracking()
            .Where(e => e.IgdbId != null && ids.Contains(e.IgdbId.Value))
            .Select(e => new { IgdbId = e.IgdbId!.Value, e.GameId })
            .Distinct()
            .ToListAsync(ct);
        return rows
            .GroupBy(row => row.IgdbId)
            .ToDictionary(
                game => game.Key.ToString(CultureInfo.InvariantCulture),
                IReadOnlyList<Guid> (game) => [.. game.Select(row => row.GameId).Order()]);
    }

    public Task<bool> HasGameDataAsync(CancellationToken ct) => db.IgdbGames.AnyAsync(ct);

    /// <summary>A game's store entries, each with what the game database said of its game.</summary>
    private IQueryable<GameDataEntryRow> GameDataEntries(Guid gameId) =>
        from e in db.StoreEntries.AsNoTracking().Where(e => e.GameId == gameId)
        join g in db.IgdbGames.AsNoTracking() on e.IgdbId equals (long?)g.IgdbId into said
        from g in said.DefaultIfEmpty()
        select new GameDataEntryRow(
            e.Id,
            e.Source,
            e.ExternalId,
            e.IgdbAskedAt,
            g == null ? null : g.CoverImageId,
            g == null ? null : g.ArtworkImageId,
            g == null || g.ArtworksRead,
            g == null ? null : (DateTimeOffset?)g.ReadAt);

    /// <summary>The first value of the entries, in the order the covers are looked for: by store, then
    /// by entry, the same every time.</summary>
    private static string? First(List<GameDataEntryRow> entries, Func<GameDataEntryRow, string?> value) =>
        entries.OrderBy(e => e.Source, StringComparer.Ordinal).ThenBy(e => e.Id).Select(value).FirstOrDefault(found => found is not null);

    private sealed record GameDataEntryRow(
        Guid Id,
        string Source,
        string ExternalId,
        DateTimeOffset? IgdbAskedAt,
        string? CoverImageId,
        string? ArtworkImageId,
        bool ArtworksRead,
        DateTimeOffset? ReadAt);

    public async Task<IReadOnlyDictionary<Guid, string?>> FindNamesAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct)
    {
        Guid[] ids = [.. gameIds];
        return await db.Games.AsNoTracking().Where(g => ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct);
    }

    public async Task<IReadOnlyList<CoverEntry>?> FindCoverEntriesAsync(Guid gameId, CancellationToken ct)
    {
        var entries = await db.StoreEntries.AsNoTracking()
            .Where(e => e.GameId == gameId)
            .Select(e => new CoverEntry(e.Id, e.Source, e.ExternalId, e.CoverPath, e.CoverAskedAt, e.HeroPath, e.HeroAskedAt))
            .ToListAsync(ct);

        // A game most often has an entry: the second question is for the id that is no game's.
        return entries.Count > 0 || await db.Games.AnyAsync(g => g.Id == gameId, ct) ? entries : null;
    }

    /// <remarks>Reads every ownership and its entry, with no index, unlike the IGDB and tags turns: the
    /// question is asked every few minutes, and is answered from a few thousand rows at most on an
    /// instance (one per game owned per linked account). An index would serve it only in part: a
    /// moment that moves cannot be the filter of a partial one, and the ownerships would still be read
    /// whole for the join. Accepted until libraries are far larger.</remarks>
    public async Task<IReadOnlyList<Guid>> ListAccountsWithCoverPathsDueAsync(DateTimeOffset askedBefore, CancellationToken ct) =>
        await HeldEntries()
            .Join(db.StoreEntries.AsNoTracking(), o => o.StoreEntryId, e => e.Id, (o, e) => new { o.LinkedAccountId, e.CoverAskedAt, e.HeroAskedAt })
            .Where(row => row.CoverAskedAt == null || row.CoverAskedAt < askedBefore || row.HeroAskedAt == null)
            .Select(row => row.LinkedAccountId)
            .Distinct()
            .ToListAsync(ct);

    public async Task<IReadOnlyList<CoverEntry>> ListCoverPathsDueAsync(Guid linkedAccountId, DateTimeOffset askedBefore, CancellationToken ct) =>
        await HeldEntries()
            .Where(o => o.LinkedAccountId == linkedAccountId)
            .Select(o => o.StoreEntryId)
            .Distinct()
            .Join(db.StoreEntries.AsNoTracking(), id => id, e => e.Id, (id, e) => e)
            .Where(e => e.CoverAskedAt == null || e.CoverAskedAt < askedBefore || e.HeroAskedAt == null)
            .OrderBy(e => e.Id)
            .Select(e => new CoverEntry(e.Id, e.Source, e.ExternalId, e.CoverPath, e.CoverAskedAt, e.HeroPath, e.HeroAskedAt))
            .ToListAsync(ct);

    /// <summary>The store entries each linked account holds: those it owns, and those its wishlist holds.</summary>
    private IQueryable<HeldEntry> HeldEntries() =>
        db.Ownerships.AsNoTracking().Select(o => new HeldEntry { LinkedAccountId = o.LinkedAccountId, StoreEntryId = o.StoreEntryId })
            .Union(db.Wishes.AsNoTracking().Select(w => new HeldEntry { LinkedAccountId = w.LinkedAccountId, StoreEntryId = w.StoreEntryId }));

    private sealed class HeldEntry
    {
        public Guid LinkedAccountId { get; init; }

        public Guid StoreEntryId { get; init; }
    }

    public async Task SetCoverPathsAsync(IReadOnlyCollection<CoverPath> paths, DateTimeOffset at, CancellationToken ct)
    {
        Guid[] ids = [.. paths.Select(path => path.StoreEntryId)];
        var entries = await db.StoreEntries.Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        foreach (var path in paths)
        {
            if (entries.TryGetValue(path.StoreEntryId, out var entry))
            {
                if (path.WithCover)
                {
                    entry.CoverPath = path.Path;
                    entry.CoverAskedAt = at;
                }

                entry.HeroPath = path.HeroPath;
                entry.HeroAskedAt = at;
            }
        }

        await SaveAsync(ct);
    }

    public Task ForgetHeroPathAsync(Guid storeEntryId, string path, CancellationToken ct) =>
        db.StoreEntries.Where(e => e.Id == storeEntryId && e.HeroPath == path)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.HeroPath, (string?)null), ct);

    public Task ForgetArtworkAsync(string imageId, CancellationToken ct) =>
        db.IgdbGames.Where(g => g.ArtworkImageId == imageId)
            .ExecuteUpdateAsync(set => set.SetProperty(g => g.ArtworkImageId, (string?)null), ct);

    public async Task<KeptImage?> FindImageAsync(Guid gameId, string kind, string slot, CancellationToken ct) =>
        await db.Images.AsNoTracking()
            .Where(i => i.GameId == gameId && i.Kind == kind && i.Slot == slot)
            .Select(i => new KeptImage(new ImageName(i.Kind, i.Source, i.Key, i.ContentType), i.CheckedAt))
            .FirstOrDefaultAsync(ct);

    public async Task<ImageName?> KeepImageAsync(Guid gameId, string slot, KeptImage image, CancellationToken ct)
    {
        var name = image.Name;
        var row = await db.Images.FirstOrDefaultAsync(i => i.GameId == gameId && i.Kind == name.Kind && i.Slot == slot, ct);
        var replaced = row is null ? null : new ImageName(row.Kind, row.Source, row.Key, row.ContentType);
        if (row is null)
        {
            row = new ImageRow { GameId = gameId, Kind = name.Kind, Slot = slot };
            db.Images.Add(row);
        }

        (row.Source, row.Key, row.ContentType, row.CheckedAt) = (name.Source, name.Key, name.ContentType, image.CheckedAt);
        await SaveAsync(ct);
        return replaced == name ? null : replaced;
    }

    // Two games, or two slots of one, may show one file: it goes only once none does.
    public Task<bool> IsImageShownAsync(ImageName image, CancellationToken ct) =>
        db.Images.AnyAsync(i => i.Kind == image.Kind && i.Source == image.Source && i.Key == image.Key, ct);

    public Task CheckedImageAsync(Guid gameId, string kind, string slot, DateTimeOffset at, CancellationToken ct) =>
        db.Images.Where(i => i.GameId == gameId && i.Kind == kind && i.Slot == slot)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.CheckedAt, at), ct);

    public async Task<IReadOnlyList<string>> ListStoresWithGameDataDueAsync(IReadOnlyCollection<string> stores, GameDataDue due, CancellationToken ct)
    {
        string[] asked = [.. stores];
        return await GameDataDue(db.StoreEntries.AsNoTracking().Where(e => asked.Contains(e.Source)), due)
            .Select(e => e.Source)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<GameDataEntry>> ListGameDataDueAsync(string store, GameDataDue due, int max, CancellationToken ct) =>
        await GameDataDue(db.StoreEntries.AsNoTracking().Where(e => e.Source == store), due)
            // Never asked first; then the oldest asked.
            .OrderBy(e => e.IgdbAskedAt != null)
            .ThenBy(e => e.IgdbAskedAt)
            .ThenBy(e => e.Id)
            .Take(max)
            .Select(e => new GameDataEntry(e.Id, e.ExternalId))
            .ToListAsync(ct);

    private static IQueryable<StoreEntryRow> GameDataDue(IQueryable<StoreEntryRow> entries, GameDataDue due) =>
        entries.Where(e => e.IgdbAskedAt == null
            || (e.IgdbId != null && e.IgdbAskedAt < due.MatchedBefore)
            || (e.IgdbId == null && e.IgdbAskedAt < due.UnknownBefore));

    public async Task SetGameDataAsync(IReadOnlyCollection<GameFacts> games, IReadOnlyCollection<GameDataMatch> matches, DateTimeOffset at, CancellationToken ct)
    {
        var said = games
            .Select(game => (Id: IgdbNumber(game.GameId), Game: game))
            .Where(game => game.Id is not null)
            .GroupBy(game => game.Id!.Value)
            .ToDictionary(group => group.Key, group => group.First().Game);
        long[] ids = [.. said.Keys];
        var kept = await db.IgdbGames.Where(g => ids.Contains(g.IgdbId)).ToDictionaryAsync(g => g.IgdbId, ct);
        foreach (var (id, game) in said)
        {
            if (!kept.TryGetValue(id, out var row))
            {
                row = new IgdbGameRow { IgdbId = id };
                db.IgdbGames.Add(row);
            }

            row.Name = game.Name;
            row.Slug = game.Slug;
            row.Url = game.Url;
            row.CoverImageId = game.CoverImageId;
            row.ArtworkImageId = game.ArtworkImageId;
            row.ArtworksRead = true;
            row.Genres = [.. game.Genres];
            row.Themes = [.. game.Themes];
            row.Summary = game.Summary;
            row.HastilySeconds = game.TimeToBeat?.Hastily;
            row.NormallySeconds = game.TimeToBeat?.Normally;
            row.CompletelySeconds = game.TimeToBeat?.Completely;
            row.TimeToBeatCount = game.TimeToBeat?.Count;
            row.ReleasedOn = game.ReleasedOn;
            row.Similar = [.. (game.Similar ?? []).Select(IgdbNumber).OfType<long>()];
            row.ReadAt = at;
        }

        Guid[] entryIds = [.. matches.Select(match => match.StoreEntryId)];
        var entries = await db.StoreEntries.Where(e => entryIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var left = new HashSet<long>();
        foreach (var match in matches)
        {
            if (entries.TryGetValue(match.StoreEntryId, out var entry))
            {
                var igdbId = match.GameId is null ? null : IgdbNumber(match.GameId);
                if (entry.IgdbId is { } before && before != igdbId)
                {
                    left.Add(before);
                }

                entry.IgdbId = igdbId;
                entry.IgdbAskedAt = at;
            }
        }

        await SaveAsync(ct);

        // The games no store entry is any more, once these changed theirs: nothing would ask about them again.
        if (left.Count > 0)
        {
            long[] forgotten = [.. left];
            await db.IgdbGames
                .Where(g => forgotten.Contains(g.IgdbId) && !db.StoreEntries.Any(e => e.IgdbId == g.IgdbId))
                .ExecuteDeleteAsync(ct);
        }
    }

    public Task SetGameDataAskedAsync(IReadOnlyCollection<Guid> storeEntryIds, DateTimeOffset at, CancellationToken ct)
    {
        Guid[] ids = [.. storeEntryIds];
        return db.StoreEntries.Where(e => ids.Contains(e.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.IgdbAskedAt, at), ct);
    }

    public async Task<IReadOnlyList<string>> ListStoresWithStoreTagsDueAsync(IReadOnlyCollection<string> stores, DateTimeOffset askedBefore, CancellationToken ct)
    {
        string[] asked = [.. stores];
        return await db.StoreEntries.AsNoTracking()
            .Where(e => asked.Contains(e.Source) && (e.TagsAskedAt == null || e.TagsAskedAt < askedBefore))
            .Select(e => e.Source)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<StoreTagEntry>> ListStoreTagsDueAsync(string store, DateTimeOffset askedBefore, int max, CancellationToken ct) =>
        await db.StoreEntries.AsNoTracking()
            .Where(e => e.Source == store && (e.TagsAskedAt == null || e.TagsAskedAt < askedBefore))
            // Never asked first; then the oldest asked.
            .OrderBy(e => e.TagsAskedAt != null)
            .ThenBy(e => e.TagsAskedAt)
            .ThenBy(e => e.Id)
            .Take(max)
            .Select(e => new StoreTagEntry(e.Id, e.ExternalId))
            .ToListAsync(ct);

    public async Task SetStoreTagsAsync(string store, IReadOnlyCollection<StoreTagName> names, IReadOnlyCollection<StoreEntryTags> tags, DateTimeOffset at, CancellationToken ct)
    {
        if (names.Count > 0)
        {
            // The store's names whole, in the place of those it gave before: a tag it renamed or dropped
            // takes its new name, or none.
            await db.StoreTagNames.Where(n => n.Source == store).ExecuteDeleteAsync(ct);
            db.StoreTagNames.AddRange(
                names
                    .Where(name => name.Id.Length is > 0 and <= Limits.StoreTagId)
                    .DistinctBy(name => name.Id, StringComparer.Ordinal)
                    .SelectMany(name => name.Names
                        .Where(said => StoreTagSchedule.Languages.Contains(said.Key) && said.Value.Length is > 0 and <= Limits.StoreTagName)
                        .Select(said => new StoreTagNameRow { Source = store, TagId = name.Id, Language = said.Key, Name = said.Value, ReadAt = at })));
        }

        Guid[] ids = [.. tags.Select(entry => entry.StoreEntryId)];
        var entries = await db.StoreEntries.Where(e => ids.Contains(e.Id) && e.Source == store).ToDictionaryAsync(e => e.Id, ct);
        // Only the entries the store said something of lose the tags they had; the others keep theirs.
        Guid[] replaced = [.. tags.Where(entry => entry.Tags is not null && entries.ContainsKey(entry.StoreEntryId)).Select(entry => entry.StoreEntryId)];
        await db.StoreEntryTags.Where(t => replaced.Contains(t.StoreEntryId)).ExecuteDeleteAsync(ct);
        foreach (var entry in tags)
        {
            if (!entries.TryGetValue(entry.StoreEntryId, out var row))
            {
                continue;
            }

            row.TagsAskedAt = at;
            if (entry.Tags is null)
            {
                continue;
            }

            row.SteamOs = entry.SteamOs is { } support ? SteamOsWords.Of(support) : null;
            db.StoreEntryTags.AddRange(
                entry.Tags
                    .Where(tag => tag.Id.Length is > 0 and <= Limits.StoreTagId)
                    .DistinctBy(tag => tag.Id, StringComparer.Ordinal)
                    .Select((tag, rank) => new StoreEntryTagRow { StoreEntryId = row.Id, TagId = tag.Id, Weight = tag.Weight, Rank = rank }));
        }

        await SaveAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> FindStoreTagsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct) =>
        Shown(await StoreTagRowsAsync(gameIds, ct));

    public async Task<GameStoreTags> FindStoreTagsAndWeightsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct)
    {
        var rows = await StoreTagRowsAsync(gameIds, ct);
        return new GameStoreTags(Shown(rows), Weighted(rows));
    }

    public async Task<IReadOnlyDictionary<Guid, SteamOsSupport>> FindSteamOsSupportAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct)
    {
        Guid[] ids = [.. gameIds];
        var rows = await db.StoreEntries.AsNoTracking()
            .Where(e => ids.Contains(e.GameId) && e.SteamOs != null)
            .Select(e => new { e.GameId, e.Source, e.Id, e.SteamOs })
            .ToListAsync(ct);
        return rows
            .GroupBy(row => row.GameId)
            .ToDictionary(
                game => game.Key,
                game => SteamOsWords.ToSupport(game.OrderBy(row => row.Source, StringComparer.Ordinal).ThenBy(row => row.Id).First().SteamOs!));
    }

    /// <summary>Every tag of every store entry of these games, as it is kept.</summary>
    private async Task<List<StoreTagOfGame>> StoreTagRowsAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken ct)
    {
        Guid[] ids = [.. gameIds];
        return await (
            from e in db.StoreEntries.AsNoTracking().Where(e => ids.Contains(e.GameId))
            join t in db.StoreEntryTags.AsNoTracking() on e.Id equals t.StoreEntryId
            select new StoreTagOfGame(e.GameId, e.Source, e.Id, t.TagId, t.Weight, t.Rank))
            .ToListAsync(ct);
    }

    /// <summary>Over the game's entries, a tag once, at its best place on any of them.</summary>
    private static Dictionary<Guid, IReadOnlyList<string>> Shown(List<StoreTagOfGame> rows) =>
        rows
            .GroupBy(row => row.GameId)
            .ToDictionary(
                game => game.Key,
                game => (IReadOnlyList<string>)
                [
                    .. game
                        .GroupBy(row => StoreTagKeys.Of(row.Source, row.TagId), StringComparer.Ordinal)
                        .OrderBy(tag => tag.Min(row => row.Rank))
                        .ThenBy(tag => tag.Key, StringComparer.Ordinal)
                        .Select(tag => tag.Key),
                ]);

    /// <summary>One entry's tags whole, the first in the order the game's facts are read.</summary>
    private static Dictionary<Guid, IReadOnlyList<WeightedStoreTag>> Weighted(List<StoreTagOfGame> rows) =>
        rows
            .GroupBy(row => row.GameId)
            .ToDictionary(
                game => game.Key,
                game =>
                {
                    var first = game.OrderBy(row => row.Source, StringComparer.Ordinal).ThenBy(row => row.EntryId).First().EntryId;
                    return (IReadOnlyList<WeightedStoreTag>)
                    [
                        .. game.Where(row => row.EntryId == first)
                            .OrderBy(row => row.Rank)
                            .Select(row => new WeightedStoreTag(StoreTagKeys.Of(row.Source, row.TagId), row.Weight, row.Rank)),
                    ];
                });

    /// <summary>One tag of one store entry of a game, as it is kept.</summary>
    private sealed record StoreTagOfGame(Guid GameId, string Source, Guid EntryId, string TagId, int Weight, int Rank);

    public async Task<DateTimeOffset?> FindStoreTagNamesReadAtAsync(string store, CancellationToken ct) =>
        await db.StoreTagNames.AsNoTracking().Where(n => n.Source == store).MaxAsync(n => (DateTimeOffset?)n.ReadAt, ct);

    public async Task<IReadOnlyList<NamedStoreTag>> ListStoreTagNamesAsync(CancellationToken ct)
    {
        var rows = await db.StoreTagNames.AsNoTracking().ToListAsync(ct);
        return
        [
            .. rows
                .GroupBy(row => StoreTagKeys.Of(row.Source, row.TagId), StringComparer.Ordinal)
                .Select(tag => new NamedStoreTag(
                    tag.Key,
                    tag.ToDictionary(row => row.Language, row => row.Name, StringComparer.Ordinal))),
        ];
    }

    /// <summary>An IGDB game's id as the table keeps it; null for what is not one.</summary>
    private static long? IgdbNumber(string id) =>
        long.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) && number > 0
            ? number
            : null;

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // What could not be kept is not left to be written by whatever saves next in this scope.
            db.ChangeTracker.Clear();
            throw;
        }
    }
}

internal sealed class EfWishlistStore(GamesDbContext db) : IWishlistStore
{
    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ListReadAtAsync(CancellationToken ct) =>
        await db.WishlistReads.AsNoTracking().ToDictionaryAsync(r => r.LinkedAccountId, r => r.ReadAt, ct);

    public async Task RecordAsync(Guid linkedAccountId, Guid snapshotId, DateTimeOffset readAt, IReadOnlyCollection<WishedEntry> wishes, CancellationToken ct)
    {
        await db.Wishes.Where(w => w.LinkedAccountId == linkedAccountId).ExecuteDeleteAsync(ct);
        await db.WishlistReads.Where(r => r.LinkedAccountId == linkedAccountId).ExecuteDeleteAsync(ct);
        db.WishlistReads.Add(new WishlistReadRow { LinkedAccountId = linkedAccountId, SnapshotId = snapshotId, ReadAt = readAt });
        db.Wishes.AddRange(wishes.Select(wish => new WishRow
        {
            LinkedAccountId = linkedAccountId,
            StoreEntryId = wish.StoreEntryId,
            Priority = wish.Priority,
            AddedAt = wish.AddedAt,
        }));
        await db.SaveChangesAsync(ct);
    }

    public async Task<OwnerWishlist> ListAsync(Guid ownerId, CancellationToken ct)
    {
        var accounts = db.LinkedAccounts.AsNoTracking().Where(a => a.OwnerId == ownerId).Select(a => a.Id);
        var rows = await (
                from wish in db.Wishes.AsNoTracking()
                where accounts.Contains(wish.LinkedAccountId)
                join entry in db.StoreEntries.AsNoTracking() on wish.StoreEntryId equals entry.Id
                join game in db.Games.AsNoTracking() on entry.GameId equals game.Id
                select new { game.Id, game.Name, wish.Priority, wish.AddedAt })
            .ToListAsync(ct);
        var readAt = await db.WishlistReads.AsNoTracking()
            .Where(r => accounts.Contains(r.LinkedAccountId))
            .MaxAsync(r => (DateTimeOffset?)r.ReadAt, ct);

        WishedGame[] games =
        [
            .. rows.GroupBy(row => row.Id).Select(game => new WishedGame(
                game.Key,
                game.First().Name,
                game.Where(row => row.Priority > 0).Select(row => row.Priority).DefaultIfEmpty(0).Min(),
                game.Min(row => row.AddedAt))),
        ];
        return new OwnerWishlist(games, readAt);
    }
}

internal sealed class EfYearReviewStore(GamesDbContext db) : IYearReviewStore
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<int>>> ListYearsAsync(IReadOnlyCollection<Guid> linkedAccountIds, CancellationToken ct)
    {
        Guid[] ids = [.. linkedAccountIds];
        var rows = await db.YearReviews.AsNoTracking()
            .Where(r => ids.Contains(r.LinkedAccountId))
            .Select(r => new { r.LinkedAccountId, r.Year })
            .ToListAsync(ct);
        return rows.GroupBy(row => row.LinkedAccountId)
            .ToDictionary(account => account.Key, IReadOnlySet<int> (account) => account.Select(row => row.Year).ToHashSet());
    }

    public async Task RecordAsync(Guid linkedAccountId, int year, Guid snapshotId, IReadOnlyCollection<MonthPlayed> months, CancellationToken ct)
    {
        var (first, next) = (new DateOnly(year, 1, 1), new DateOnly(year + 1, 1, 1));
        await db.MonthlyPlaytime
            .Where(m => m.LinkedAccountId == linkedAccountId && m.Month >= first && m.Month < next)
            .ExecuteDeleteAsync(ct);
        await db.YearReviews.Where(r => r.LinkedAccountId == linkedAccountId && r.Year == year).ExecuteDeleteAsync(ct);

        db.YearReviews.Add(new YearReviewRow { LinkedAccountId = linkedAccountId, Year = year, SnapshotId = snapshotId });
        db.MonthlyPlaytime.AddRange(months.Select(month => new MonthlyPlaytimeRow
        {
            LinkedAccountId = linkedAccountId,
            StoreEntryId = month.StoreEntryId,
            Month = month.Month,
            PlaytimeSeconds = (long)month.Playtime.TotalSeconds,
            Sessions = month.Sessions,
            SnapshotId = snapshotId,
        }));
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<(Guid LinkedAccountId, int Year, bool Played, bool ReadingsCounted)>> ListOwnerYearsAsync(Guid ownerId, CancellationToken ct) =>
        [
            .. (await (
                from review in db.YearReviews.AsNoTracking()
                join account in db.LinkedAccounts on review.LinkedAccountId equals account.Id
                where account.OwnerId == ownerId
                select new
                {
                    review.LinkedAccountId,
                    review.Year,
                    Played = db.MonthlyPlaytime.Any(month => month.LinkedAccountId == review.LinkedAccountId && month.SnapshotId == review.SnapshotId),
                    ReadingsCounted = db.PlaytimeGains.Any(gain => gain.LinkedAccountId == review.LinkedAccountId
                        && gain.Day >= new DateOnly(review.Year, 1, 1)
                        && gain.Day <= new DateOnly(review.Year, 12, 31)),
                })
                .ToListAsync(ct))
                .Select(row => (row.LinkedAccountId, row.Year, row.Played, row.ReadingsCounted)),
        ];

    public async Task<IReadOnlyList<PlayedMonth>> ListPlayedAsync(Guid ownerId, Guid? gameId, DateOnly? month, CancellationToken ct)
    {
        // A condition is added only when it is asked for, so that each query is planned as it is
        // written: one month comes from the primary key (the account, then the month), one game from
        // the index on the store entry.
        var played =
            from row in db.MonthlyPlaytime.AsNoTracking()
            join account in db.LinkedAccounts on row.LinkedAccountId equals account.Id
            where account.OwnerId == ownerId
            join entry in db.StoreEntries on row.StoreEntryId equals entry.Id
            select new { row.Month, entry.GameId, row.PlaytimeSeconds };
        if (gameId is { } game)
        {
            played = played.Where(row => row.GameId == game);
        }

        if (month is { } asked)
        {
            played = played.Where(row => row.Month == asked);
        }

        var rows = await played
            .GroupBy(row => new { row.Month, row.GameId })
            .Select(group => new { group.Key.Month, group.Key.GameId, PlaytimeSeconds = group.Sum(row => row.PlaytimeSeconds) })
            .ToListAsync(ct);
        return [.. rows.Select(row => new PlayedMonth(row.Month, row.GameId, TimeSpan.FromSeconds(row.PlaytimeSeconds)))];
    }
}

internal sealed class EfLibraryStore(GamesDbContext db) : ILibraryStore
{
    public Task<int> CountAwaitingDetailsAsync(Guid ownerId, CancellationToken ct) =>
        (from ownership in db.Ownerships
         join account in db.LinkedAccounts on ownership.LinkedAccountId equals account.Id
         join entry in db.StoreEntries on ownership.StoreEntryId equals entry.Id
         where account.OwnerId == ownerId
         select (entry.IgdbAskedAt == null ? 1 : 0) + (entry.TagsAskedAt == null ? 1 : 0))
        .SumAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, Ownership>> FindOwnershipsAsync(Guid linkedAccountId, CancellationToken ct)
    {
        var rows = await db.Ownerships.AsNoTracking().Where(o => o.LinkedAccountId == linkedAccountId).ToListAsync(ct);
        return rows.ToDictionary(row => row.StoreEntryId, Known);
    }

    public async Task<IReadOnlyList<AccountOwnership>> FindGameOwnershipsAsync(Guid ownerId, Guid gameId, CancellationToken ct)
    {
        var rows = await (
            from ownership in db.Ownerships.AsNoTracking()
            join account in db.LinkedAccounts on ownership.LinkedAccountId equals account.Id
            where account.OwnerId == ownerId
            join entry in db.StoreEntries on ownership.StoreEntryId equals entry.Id
            where entry.GameId == gameId
            select ownership)
            .ToListAsync(ct);
        return [.. rows.Select(row => new AccountOwnership(row.LinkedAccountId, Known(row)))];
    }

    public async Task SaveAsync(IReadOnlyCollection<AccountOwnership> owned, CancellationToken ct)
    {
        // One query for every row: what the pairs ask for is picked out of the few rows the two lists
        // of ids select.
        var accounts = owned.Select(o => o.LinkedAccountId).Distinct().ToList();
        var entries = owned.Select(o => o.Ownership.StoreEntryId).Distinct().ToList();
        var rows = await db.Ownerships
            .Where(o => accounts.Contains(o.LinkedAccountId) && entries.Contains(o.StoreEntryId))
            .ToDictionaryAsync(o => (o.LinkedAccountId, o.StoreEntryId), ct);
        foreach (var (linkedAccountId, ownership) in owned)
        {
            Set(rows[(linkedAccountId, ownership.StoreEntryId)], ownership);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RemovedEntry>> ListRemovedAsync(Guid ownerId, Guid? gameId, CancellationToken ct)
    {
        var removed =
            from ownership in db.Ownerships.AsNoTracking()
            join account in db.LinkedAccounts on ownership.LinkedAccountId equals account.Id
            where account.OwnerId == ownerId && ownership.UnlistedSince != null
            join entry in db.StoreEntries on ownership.StoreEntryId equals entry.Id
            join game in db.Games on entry.GameId equals game.Id
            select new
            {
                GameId = game.Id,
                GameName = game.Name,
                StoreEntryId = entry.Id,
                LinkedAccountId = account.Id,
                entry.Source,
                entry.ExternalId,
                ownership.UnlistedSince,
                ownership.ListedAgainSince,
                ownership.NoticeDismissedAt,
            };
        if (gameId is { } asked)
        {
            removed = removed.Where(row => row.GameId == asked);
        }

        var rows = await removed.ToListAsync(ct);
        return [.. rows.Select(row => new RemovedEntry(
            row.GameId,
            row.GameName,
            row.StoreEntryId,
            row.LinkedAccountId,
            row.Source,
            row.ExternalId,
            row.UnlistedSince!.Value,
            row.ListedAgainSince,
            row.NoticeDismissedAt))];
    }

    private static Ownership Known(OwnershipRow row) =>
        new(
            row.StoreEntryId,
            Playtime(row.PlaytimeSeconds),
            row.LastPlayedAt,
            row.FirstSeenAt,
            row.AsOf,
            row.SnapshotId,
            Playtime(row.RecentPlaytimeSeconds),
            row.UnlistedSince,
            row.MissingSince,
            row.ListedAgainSince,
            row.NoticeDismissedAt);

    private static void Set(OwnershipRow row, Ownership ownership)
    {
        row.PlaytimeSeconds = Seconds(ownership.Playtime);
        row.LastPlayedAt = ownership.LastPlayedAt;
        row.FirstSeenAt = ownership.FirstSeenAt;
        row.AsOf = ownership.AsOf;
        row.SnapshotId = ownership.SnapshotId;
        row.RecentPlaytimeSeconds = Seconds(ownership.RecentPlaytime);
        row.UnlistedSince = ownership.UnlistedSince;
        row.MissingSince = ownership.MissingSince;
        row.ListedAgainSince = ownership.ListedAgainSince;
        row.NoticeDismissedAt = ownership.NoticeDismissedAt;
    }

    public async Task RecordAsync(
        Guid linkedAccountId,
        Guid snapshotId,
        IReadOnlyCollection<Observation> said,
        IReadOnlyCollection<Ownership> owned,
        CancellationToken ct)
    {
        db.Observations.AddRange(said.Select(observation => new ObservationRow
        {
            SnapshotId = snapshotId,
            StoreEntryId = observation.StoreEntryId,
            PlaytimeSeconds = Seconds(observation.Playtime),
            KnownPlaytimeSeconds = Seconds(observation.KnownPlaytime),
            RecentPlaytimeSeconds = Seconds(observation.RecentPlaytime),
            LastPlayedAt = observation.LastPlayedAt,
        }));

        Guid[] entries = [.. owned.Select(ownership => ownership.StoreEntryId)];
        var rows = await db.Ownerships
            .Where(o => o.LinkedAccountId == linkedAccountId && entries.Contains(o.StoreEntryId))
            .ToDictionaryAsync(o => o.StoreEntryId, ct);
        foreach (var ownership in owned)
        {
            if (!rows.TryGetValue(ownership.StoreEntryId, out var row))
            {
                row = new OwnershipRow { LinkedAccountId = linkedAccountId, StoreEntryId = ownership.StoreEntryId };
                db.Ownerships.Add(row);
            }

            Set(row, ownership);
        }

        await db.SaveChangesAsync(ct);

        // The gains of this reading and of every one after it: a reading older than what is known
        // changes what the next one gained. A reading of today rewrites its own rows only (about 0.2 s
        // for 2,000 games and three years of daily readings); one dated before the whole history
        // rewrites all of it (about 4 s there), inside the transaction that holds the catalogue lock.
        await db.Database.ExecuteSqlRawAsync(ClearGainsSince, [linkedAccountId, snapshotId], ct);
        await WithoutJitAsync(() => db.Database.ExecuteSqlRawAsync(GainsSince, [linkedAccountId, snapshotId], ct), ct);
    }

    public Task<IReadOnlyList<OwnedEntry>> ListAsync(Guid ownerId, CancellationToken ct) => ListAsync(ownerId, null, ct);

    public Task<IReadOnlyList<OwnedEntry>> ListGameAsync(Guid ownerId, Guid gameId, CancellationToken ct) =>
        ListAsync(ownerId, gameId, ct);

    /// <summary>The owner's library, or one game of it: one statement, so what was said of a game is read
    /// in the same snapshot as its entries.</summary>
    private async Task<IReadOnlyList<OwnedEntry>> ListAsync(Guid ownerId, Guid? gameId, CancellationToken ct)
    {
        var rows = await (
            from ownership in db.Ownerships.AsNoTracking()
            join account in db.LinkedAccounts on ownership.LinkedAccountId equals account.Id
            where account.OwnerId == ownerId && ownership.UnlistedSince == null
            join entry in db.StoreEntries on ownership.StoreEntryId equals entry.Id
            where gameId == null || entry.GameId == gameId
            join game in db.Games on entry.GameId equals game.Id
            join choice in db.CoverChoices.Where(c => c.OwnerId == ownerId) on game.Id equals choice.GameId into chosen
            from choice in chosen.DefaultIfEmpty()
            join status in db.Statuses.Where(s => s.OwnerId == ownerId) on game.Id equals status.GameId into set
            from status in set.DefaultIfEmpty()
            join mark in db.EndlessMarks.Where(m => m.OwnerId == ownerId) on game.Id equals mark.GameId into marked
            from mark in marked.DefaultIfEmpty()
            join favourite in db.Favourites.Where(f => f.OwnerId == ownerId) on game.Id equals favourite.GameId into loved
            from favourite in loved.DefaultIfEmpty()
            join answer in db.NotFinished.Where(a => a.OwnerId == ownerId) on game.Id equals answer.GameId into answered
            from answer in answered.DefaultIfEmpty()
            select new
            {
                GameId = game.Id,
                GameName = game.Name,
                StoreEntryId = entry.Id,
                LinkedAccountId = account.Id,
                entry.Source,
                entry.ExternalId,
                ownership.PlaytimeSeconds,
                ownership.RecentPlaytimeSeconds,
                ownership.LastPlayedAt,
                ownership.FirstSeenAt,
                ownership.AsOf,
                ownership.MissingSince,
                CoverSource = choice == null ? null : choice.Source,
                Status = status == null ? null : status.Status,
                StatusSetAt = status == null ? (DateTimeOffset?)null : status.SetAt,
                EndlessSince = mark == null ? (DateTimeOffset?)null : mark.MarkedAt,
                NotFinishedSeconds = answer == null ? (long?)null : answer.PlaytimeSeconds,
                NotFinishedAt = answer == null ? (DateTimeOffset?)null : answer.AnsweredAt,
                FavouriteSince = favourite == null ? (DateTimeOffset?)null : favourite.MarkedAt,
            })
            .ToListAsync(ct);
        return [.. rows.Select(row => new OwnedEntry(
            row.GameId,
            row.GameName,
            row.StoreEntryId,
            row.LinkedAccountId,
            row.Source,
            row.ExternalId,
            Playtime(row.PlaytimeSeconds),
            Playtime(row.RecentPlaytimeSeconds),
            row.LastPlayedAt,
            row.FirstSeenAt,
            row.AsOf,
            row.MissingSince,
            row.CoverSource,
            Standing(row.Status, row.StatusSetAt, row.EndlessSince, row.NotFinishedSeconds, row.NotFinishedAt, row.FavouriteSince)))];
    }

    public async Task<GameStanding> FindStandingAsync(Guid ownerId, Guid gameId, CancellationToken ct)
    {
        // One statement, so one snapshot: what was written meanwhile is all seen or all not.
        var row = await db.Games.AsNoTracking()
            .Where(g => g.Id == gameId)
            .Select(g => new
            {
                Status = db.Statuses.Where(s => s.OwnerId == ownerId && s.GameId == g.Id).Select(s => s.Status).FirstOrDefault(),
                StatusSetAt = db.Statuses.Where(s => s.OwnerId == ownerId && s.GameId == g.Id).Select(s => (DateTimeOffset?)s.SetAt).FirstOrDefault(),
                EndlessSince = db.EndlessMarks.Where(m => m.OwnerId == ownerId && m.GameId == g.Id).Select(m => (DateTimeOffset?)m.MarkedAt).FirstOrDefault(),
                NotFinishedSeconds = db.NotFinished.Where(a => a.OwnerId == ownerId && a.GameId == g.Id).Select(a => (long?)a.PlaytimeSeconds).FirstOrDefault(),
                NotFinishedAt = db.NotFinished.Where(a => a.OwnerId == ownerId && a.GameId == g.Id).Select(a => (DateTimeOffset?)a.AnsweredAt).FirstOrDefault(),
                FavouriteSince = db.Favourites.Where(f => f.OwnerId == ownerId && f.GameId == g.Id).Select(f => (DateTimeOffset?)f.MarkedAt).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(ct);
        return row is null
            ? GameStanding.None
            : Standing(row.Status, row.StatusSetAt, row.EndlessSince, row.NotFinishedSeconds, row.NotFinishedAt, row.FavouriteSince);
    }

    public async Task SetStatusAsync(Guid ownerId, Guid gameId, GameStatus? status, DateTimeOffset at, CancellationToken ct)
    {
        if (status is not { } set)
        {
            await db.Statuses.Where(s => s.OwnerId == ownerId && s.GameId == gameId).ExecuteDeleteAsync(ct);
            return;
        }

        // One statement: two statuses set at once leave one row, the later one's. The same status again
        // is no change, and keeps the date it was first set.
        var word = StatusWords.Of(set);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.statuses (owner_id, game_id, status, set_at) VALUES ({ownerId}, {gameId}, {word}, {at})
            ON CONFLICT (owner_id, game_id) DO UPDATE SET status = excluded.status, set_at = excluded.set_at
            WHERE statuses.status <> excluded.status
            """,
            ct);
    }

    public async Task SetEndlessAsync(Guid ownerId, Guid gameId, bool endless, DateTimeOffset at, CancellationToken ct)
    {
        if (!endless)
        {
            await db.EndlessMarks.Where(m => m.OwnerId == ownerId && m.GameId == gameId).ExecuteDeleteAsync(ct);
            return;
        }

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.endless_marks (owner_id, game_id, marked_at) VALUES ({ownerId}, {gameId}, {at})
            ON CONFLICT (owner_id, game_id) DO NOTHING
            """,
            ct);
    }

    public async Task SetFavouriteAsync(Guid ownerId, Guid gameId, bool favourite, DateTimeOffset at, CancellationToken ct)
    {
        if (!favourite)
        {
            await db.Favourites.Where(f => f.OwnerId == ownerId && f.GameId == gameId).ExecuteDeleteAsync(ct);
            return;
        }

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.favourites (owner_id, game_id, marked_at) VALUES ({ownerId}, {gameId}, {at})
            ON CONFLICT (owner_id, game_id) DO NOTHING
            """,
            ct);
    }

    public async Task SetAsideAsync(Guid ownerId, Guid gameId, bool setAside, DateTimeOffset at, CancellationToken ct)
    {
        if (!setAside)
        {
            await db.SetAside.Where(s => s.OwnerId == ownerId && s.GameId == gameId).ExecuteDeleteAsync(ct);
            return;
        }

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.set_aside (owner_id, game_id, set_at) VALUES ({ownerId}, {gameId}, {at})
            ON CONFLICT (owner_id, game_id) DO UPDATE SET set_at = excluded.set_at
            """,
            ct);
    }

    public async Task<IReadOnlyList<SetAsideMark>> ListSetAsideAsync(Guid ownerId, DateTimeOffset since, CancellationToken ct) =>
        await db.SetAside.AsNoTracking()
            .Where(s => s.OwnerId == ownerId && s.SetAt > since)
            .Select(s => new SetAsideMark(s.GameId, s.SetAt))
            .ToListAsync(ct);

    public async Task SetNotFinishedAsync(Guid ownerId, Guid gameId, TimeSpan? playtime, DateTimeOffset at, CancellationToken ct)
    {
        if (playtime is not { } played)
        {
            await db.NotFinished.Where(a => a.OwnerId == ownerId && a.GameId == gameId).ExecuteDeleteAsync(ct);
            return;
        }

        // One statement: two answers at once leave one row, the later one's. An answer replaces the one
        // before, time and date: it is the time of the last answer that is counted from.
        var seconds = (long)played.TotalSeconds;
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.not_finished (owner_id, game_id, playtime_seconds, answered_at) VALUES ({ownerId}, {gameId}, {seconds}, {at})
            ON CONFLICT (owner_id, game_id) DO UPDATE SET playtime_seconds = excluded.playtime_seconds, answered_at = excluded.answered_at
            """,
            ct);
    }

    /// <summary>What an owner says of a game, from what is kept of it: a status kept here is one they set
    /// by hand.</summary>
    private static GameStanding Standing(
        string? status,
        DateTimeOffset? setAt,
        DateTimeOffset? endlessSince,
        long? notFinishedSeconds,
        DateTimeOffset? notFinishedAt,
        DateTimeOffset? favouriteSince) =>
        status is null && endlessSince is null && notFinishedAt is null && favouriteSince is null
            ? GameStanding.None
            : new GameStanding(
                status is not null && setAt is { } since ? new StatusSet(StatusWords.ToStatus(status), StatusOrigin.Hand, since) : null,
                endlessSince,
                notFinishedSeconds is { } seconds && notFinishedAt is { } answeredAt
                    ? new NotFinishedAnswer(TimeSpan.FromSeconds(seconds), answeredAt)
                    : null,
                favouriteSince);

    public Task<string?> FindCoverChoiceAsync(Guid ownerId, Guid gameId, CancellationToken ct) =>
        db.CoverChoices.AsNoTracking()
            .Where(c => c.OwnerId == ownerId && c.GameId == gameId)
            .Select(c => c.Source)
            .FirstOrDefaultAsync(ct);

    public async Task<string?> FindTimeZoneAsync(Guid ownerId, CancellationToken ct) =>
        await db.OwnerTimeZones.AsNoTracking().Where(z => z.OwnerId == ownerId).Select(z => z.TimeZone).FirstOrDefaultAsync(ct);

    public Task<bool> KnowsTimeZoneAsync(string timeZone, CancellationToken ct) =>
        db.Database
            .SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM pg_timezone_names WHERE name = {timeZone}) AS \"Value\"")
            .SingleAsync(ct);

    public async Task SetTimeZoneAsync(Guid ownerId, string timeZone, DateTimeOffset at, bool rewrite, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.owner_time_zones (owner_id, time_zone, set_at) VALUES ({ownerId}, {timeZone}, {at})
            ON CONFLICT (owner_id) DO UPDATE SET time_zone = excluded.time_zone, set_at = excluded.set_at
            """,
            ct);
        if (!rewrite)
        {
            return;
        }

        // Every gain of the owner's accounts written again, from each one's first reading: GainsSince reads
        // the zone it counts days in for itself. About 2.5 s for three years of daily readings of 1,300 games.
        var accounts = await db.LinkedAccounts.AsNoTracking().Where(a => a.OwnerId == ownerId).Select(a => a.Id).ToListAsync(ct);
        foreach (var account in accounts)
        {
            var first = await db.RawSnapshots.AsNoTracking()
                .Where(snapshot => snapshot.LinkedAccountId == account)
                .OrderBy(snapshot => snapshot.TakenAt)
                .ThenBy(snapshot => snapshot.Id)
                .Select(snapshot => (Guid?)snapshot.Id)
                .FirstOrDefaultAsync(ct);
            if (first is { } since)
            {
                await db.Database.ExecuteSqlRawAsync(ClearGainsSince, [account, since], ct);
                await WithoutJitAsync(() => db.Database.ExecuteSqlRawAsync(GainsSince, [account, since], ct), ct);
            }
        }
    }

    public async Task SetCoverChoiceAsync(Guid ownerId, Guid gameId, string? source, DateTimeOffset at, CancellationToken ct)
    {
        if (source is null)
        {
            await db.CoverChoices.Where(c => c.OwnerId == ownerId && c.GameId == gameId).ExecuteDeleteAsync(ct);
            return;
        }

        // One statement: two choices made at once leave one row, the later one's.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.cover_choices (owner_id, game_id, source, chosen_at) VALUES ({ownerId}, {gameId}, {source}, {at})
            ON CONFLICT (owner_id, game_id) DO UPDATE SET source = excluded.source, chosen_at = excluded.chosen_at
            """,
            ct);
    }

    public async Task<DateTimeOffset?> FindFirstSeenAsync(Guid ownerId, CancellationToken ct) =>
        await (
            from ownership in db.Ownerships.AsNoTracking()
            join account in db.LinkedAccounts on ownership.LinkedAccountId equals account.Id
            where account.OwnerId == ownerId && ownership.UnlistedSince == null
            select (DateTimeOffset?)ownership.FirstSeenAt)
            .MinAsync(ct);

    public async Task<IReadOnlyList<PlayedDay>> ListPlayedAsync(Guid ownerId, Guid? gameId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        // The gains were taken when the readings were written: what is left is to add up those of the
        // days asked, from the index on the account and the day (or, for one game, on its store
        // entries and the day), for the ownerships still in the library. A condition is added only
        // when it is asked for, so that each query is planned as it is written.
        var gains =
            from gain in db.PlaytimeGains.AsNoTracking()
            join account in db.LinkedAccounts on gain.LinkedAccountId equals account.Id
            where account.OwnerId == ownerId
            join ownership in db.Ownerships
                on new { gain.LinkedAccountId, gain.StoreEntryId } equals new { ownership.LinkedAccountId, ownership.StoreEntryId }
            where ownership.UnlistedSince == null
            join entry in db.StoreEntries on gain.StoreEntryId equals entry.Id
            select new { gain.Day, entry.GameId, gain.Seconds };
        if (gameId is { } game)
        {
            gains = gains.Where(gain => gain.GameId == game);
        }

        if (from is { } first)
        {
            gains = gains.Where(gain => gain.Day >= first);
        }

        if (to is { } last)
        {
            gains = gains.Where(gain => gain.Day <= last);
        }

        var rows = await gains
            .GroupBy(gain => new { gain.Day, gain.GameId })
            .Select(day => new { day.Key.Day, day.Key.GameId, Seconds = day.Sum(gain => gain.Seconds) })
            .ToListAsync(ct);
        return [.. rows.Select(row => new PlayedDay(row.Day, row.GameId, TimeSpan.FromSeconds(row.Seconds)))];
    }

    /// <summary>Runs a statement with PostgreSQL's just-in-time compilation off. The planner decides to
    /// compile from the cost it estimates, and it estimates the readings of <see cref="GainsSince"/> many
    /// times too high (rows read through the primary key are priced as if they were scattered, when a
    /// snapshot's rows are written together): the statement would be compiled at each reading, which
    /// takes about as long as running it. The setting is the transaction's own and ends with it: the
    /// statement runs inside the transaction its caller is in.</summary>
    private async Task WithoutJitAsync(Func<Task> run, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("the just-in-time compilation is turned off for a transaction, and none is under way");
        }

        await db.Database.ExecuteSqlRawAsync(JitOff, ct);
        await run();
    }

    private const string JitOff = "SET LOCAL jit = off";

    /// <summary>Deletes the gains of a linked account's readings from one of them on, before
    /// <see cref="GainsSince"/> writes them again: {0} is the account, {1} the reading.</summary>
    private const string ClearGainsSince =
        """
        DELETE FROM games.playtime_gains g
        USING games.raw_snapshots s, games.raw_snapshots since
        WHERE since.id = {1} AND since.linked_account_id = {0}
          AND g.snapshot_id = s.id
          AND s.linked_account_id = {0}
          AND (s.taken_at, s.id) >= (since.taken_at, since.id)
        """;

    /// <summary>Writes again the gains of a linked account's readings from one of them on: {0} is the
    /// account, {1} the reading, counted from with the readings after it in the order of their dates, then
    /// of their ids (two readings of the same moment come in the order they were recorded).
    ///
    /// For each store entry, the readings that knew a total (<c>known_playtime_seconds</c>) are taken in
    /// that order: a total greater than the one before is a gain, kept with the reading that shows it; a
    /// total that went down gives nothing, and neither does the first one, where the count starts. A
    /// reading that knew no total is skipped, so the next one is compared with the last that did.
    ///
    /// The first reading of each entry from {1} on is compared with the last one before {1} that knew a
    /// total, however far back: the snapshots are walked backwards from {1}, one row looked up in each,
    /// and the walk stops at the first that has one, or at the earliest reading that listed the entry: one
    /// bought in the reading {1} is looked up nowhere.
    ///
    /// A gain is of the day its game was last played, when the reading says that moment and it lies after
    /// the reading before and not after its own; otherwise of the day of its reading. A day in the time zone
    /// of the account's owner (<c>owner_time_zones</c>), UTC while they have none.
    ///
    /// The migration <c>PlaytimeGains</c> wrote the rows of the readings before it by the same rule: keep
    /// the two together. The gains are only written here and there: a statement that changes the
    /// observations (a migration that corrects them) writes them again too, or the history keeps the
    /// old differences.</summary>
    private const string GainsSince =
        """
        WITH since AS (
            SELECT taken_at, id FROM games.raw_snapshots WHERE id = {1} AND linked_account_id = {0}
        ),
        readings AS (
            SELECT s.id AS snapshot_id,
                   o.store_entry_id,
                   s.taken_at,
                   o.last_played_at,
                   o.known_playtime_seconds AS known,
                   LAG(o.known_playtime_seconds) OVER reading AS before,
                   LAG(s.taken_at) OVER reading AS before_at
            FROM since
            JOIN games.raw_snapshots s ON s.linked_account_id = {0} AND (s.taken_at, s.id) >= (since.taken_at, since.id)
            JOIN games.observations o ON o.snapshot_id = s.id
            WHERE o.known_playtime_seconds IS NOT NULL
            WINDOW reading AS (PARTITION BY o.store_entry_id ORDER BY s.taken_at, s.id)
        ),
        gains AS (
            SELECT r.snapshot_id, r.store_entry_id, r.taken_at, r.last_played_at, r.before_at, r.known - r.before AS gained
            FROM readings r
            WHERE r.before IS NOT NULL AND r.known > r.before
            UNION ALL
            SELECT r.snapshot_id, r.store_entry_id, r.taken_at, r.last_played_at, earlier.taken_at, r.known - earlier.known
            FROM readings r
            CROSS JOIN since
            JOIN games.ownerships w ON w.linked_account_id = {0} AND w.store_entry_id = r.store_entry_id
            CROSS JOIN LATERAL (
                SELECT p.known_playtime_seconds AS known, ps.taken_at
                FROM games.raw_snapshots ps
                JOIN games.observations p ON p.snapshot_id = ps.id
                WHERE ps.linked_account_id = {0}
                  AND ps.taken_at >= w.first_seen_at
                  AND (ps.taken_at, ps.id) < (since.taken_at, since.id)
                  AND p.store_entry_id = r.store_entry_id
                  AND p.known_playtime_seconds IS NOT NULL
                ORDER BY ps.taken_at DESC, ps.id DESC
                LIMIT 1) earlier
            WHERE r.before IS NULL
              AND r.known > earlier.known
        )
        INSERT INTO games.playtime_gains (snapshot_id, store_entry_id, linked_account_id, day, seconds)
        SELECT g.snapshot_id,
               g.store_entry_id,
               {0},
               (CASE WHEN g.last_played_at > g.before_at AND g.last_played_at <= g.taken_at
                     THEN g.last_played_at
                     ELSE g.taken_at
                END AT TIME ZONE COALESCE(
                    (SELECT z.time_zone
                     FROM games.owner_time_zones z
                     JOIN games.linked_accounts a ON a.owner_id = z.owner_id
                     WHERE a.id = {0}),
                    'UTC'))::date,
               g.gained
        FROM gains g
        """;

    private static long? Seconds(TimeSpan? playtime) => playtime is { } value ? (long)value.TotalSeconds : null;

    private static TimeSpan? Playtime(long? seconds) => seconds is { } value ? TimeSpan.FromSeconds(value) : null;

}

internal sealed class EfPriceStore(GamesDbContext db) : IPriceStore
{
    public async Task<IReadOnlyList<string>> ListCountriesDueAsync(
        string store, string defaultCountry, DateTimeOffset dueBefore, DateTimeOffset retryBefore, DateTimeOffset now, CancellationToken ct) =>
        await Due(store, defaultCountry, dueBefore, retryBefore, now).Select(due => due.Country).Distinct().ToListAsync(ct);

    public async Task<IReadOnlyList<PriceDue>> ListDueAsync(
        string store, string country, string defaultCountry, DateTimeOffset dueBefore, DateTimeOffset retryBefore, DateTimeOffset now, int max, CancellationToken ct)
    {
        var due = await Due(store, defaultCountry, dueBefore, retryBefore, now)
            .Where(entry => entry.Country == country)
            .GroupBy(entry => new { entry.StoreEntryId, entry.ExternalId })
            .Select(entry => new { entry.Key.StoreEntryId, entry.Key.ExternalId, AskedAt = entry.Max(e => e.AskedAt) })
            .OrderBy(entry => entry.AskedAt.HasValue)
            .ThenBy(entry => entry.AskedAt)
            .ThenBy(entry => entry.StoreEntryId)
            .Take(max)
            .ToListAsync(ct);
        return [.. due.Select(entry => new PriceDue(entry.StoreEntryId, entry.ExternalId))];
    }

    public async Task RecordAsync(string country, DateTimeOffset readAt, IReadOnlyCollection<PriceRecord> records, CancellationToken ct)
    {
        Guid[] entries = [.. records.Select(record => record.StoreEntryId).Distinct()];
        var current = await db.Prices
            .Where(price => price.Country == country && entries.Contains(price.StoreEntryId))
            .ToDictionaryAsync(price => price.StoreEntryId, ct);
        var open = await db.PricePeriods
            .Where(period => period.Country == country && period.EndedAt == null && entries.Contains(period.StoreEntryId))
            .ToDictionaryAsync(period => period.StoreEntryId, ct);

        foreach (var (entryId, item) in records)
        {
            if (!current.TryGetValue(entryId, out var row))
            {
                row = new PriceRow { StoreEntryId = entryId, Country = country };
                db.Prices.Add(row);
                current[entryId] = row;
            }

            row.AskedAt = readAt;
            if (item is null)
            {
                continue;
            }

            var price = item.Price;
            row.ReadAt = readAt;
            row.Currency = price?.Currency;
            row.Final = price?.Final;
            row.Original = price?.Original;
            row.DiscountPercent = price?.DiscountPercent;
            row.DiscountEndsAt = price?.DiscountEndsAt;
            row.LowestRecent = price?.LowestRecent;
            row.Free = item.Free;
            row.ReviewPercent = item.ReviewPercent;
            row.ReviewCount = item.ReviewCount;

            var holding = open.GetValueOrDefault(entryId);
            if (holding is not null && price is not null
                && holding.Currency == price.Currency
                && holding.Final == price.Final
                && holding.Original == price.Original
                && holding.DiscountPercent == price.DiscountPercent)
            {
                holding.LastSeenAt = readAt;
                continue;
            }

            if (holding is not null)
            {
                holding.EndedAt = readAt;
                open.Remove(entryId);
            }

            if (price is not null)
            {
                var started = new PricePeriodRow
                {
                    Id = Guid.CreateVersion7(),
                    StoreEntryId = entryId,
                    Country = country,
                    Currency = price.Currency,
                    Final = price.Final,
                    Original = price.Original,
                    DiscountPercent = price.DiscountPercent,
                    StartedAt = readAt,
                    LastSeenAt = readAt,
                };
                db.PricePeriods.Add(started);
                open[entryId] = started;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, GamePrice>> ListForGamesAsync(IReadOnlyCollection<Guid> gameIds, string country, CancellationToken ct)
    {
        var rows = await (
                from price in db.Prices.AsNoTracking()
                join entry in db.StoreEntries.AsNoTracking() on price.StoreEntryId equals entry.Id
                where price.Country == country && price.ReadAt != null && gameIds.Contains(entry.GameId)
                select new { entry.GameId, Price = price, ReadAt = price.ReadAt!.Value })
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return new Dictionary<Guid, GamePrice>();
        }

        Guid[] entries = [.. rows.Select(row => row.Price.StoreEntryId)];
        var periods = (await db.PricePeriods.AsNoTracking()
                .Where(period => period.Country == country && entries.Contains(period.StoreEntryId))
                .ToListAsync(ct))
            .ToLookup(period => period.StoreEntryId);

        // A game sold through several entries of a store costs what the cheapest of them costs; one not sold
        // anywhere is free when an entry says so.
        return rows
            .GroupBy(row => row.GameId)
            .ToDictionary(
                game => game.Key,
                game =>
                {
                    var row = game
                        .OrderBy(row => row.Price.Final is null)
                        .ThenBy(row => row.Price.Final)
                        .ThenByDescending(row => row.Price.Free)
                        .ThenBy(row => row.Price.StoreEntryId)
                        .First();
                    return Of(row.Price, row.ReadAt, periods[row.Price.StoreEntryId]);
                });
    }

    public async Task<IReadOnlyList<PricePeriod>> ListHistoryAsync(Guid gameId, string country, CancellationToken ct)
    {
        var entry = await (
                from price in db.Prices.AsNoTracking()
                join store in db.StoreEntries.AsNoTracking() on price.StoreEntryId equals store.Id
                where price.Country == country && store.GameId == gameId
                    && db.PricePeriods.Any(period => period.StoreEntryId == price.StoreEntryId && period.Country == country)
                orderby price.Final == null, price.Final, price.Free descending, price.StoreEntryId
                select (Guid?)price.StoreEntryId)
            .FirstOrDefaultAsync(ct);
        if (entry is null)
        {
            return [];
        }

        return await db.PricePeriods.AsNoTracking()
            .Where(period => period.Country == country && period.StoreEntryId == entry)
            .OrderBy(period => period.StartedAt)
            .ThenBy(period => period.Id)
            .Select(period => new PricePeriod(
                period.Currency, period.Final, period.Original, period.DiscountPercent, period.StartedAt, period.LastSeenAt, period.EndedAt))
            .ToListAsync(ct);
    }

    public Task<string?> FindCountryAsync(Guid ownerId, CancellationToken ct) =>
        db.OwnerStoreCountries.AsNoTracking().Where(c => c.OwnerId == ownerId).Select(c => c.Country).FirstOrDefaultAsync(ct);

    public async Task SetCountryAsync(Guid ownerId, string country, DateTimeOffset at, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.owner_store_countries (owner_id, country, set_at) VALUES ({ownerId}, {country}, {at})
            ON CONFLICT (owner_id) DO UPDATE SET country = excluded.country, set_at = excluded.set_at
            """,
            ct);

    /// <summary>Each wished entry of the store in the country of each owner who wishes it, with when it was last
    /// asked about there, when it is due there.</summary>
    private IQueryable<DueEntry> Due(string store, string defaultCountry, DateTimeOffset dueBefore, DateTimeOffset retryBefore, DateTimeOffset now) =>
        from wished in
            from wish in db.Wishes.AsNoTracking()
            join account in db.LinkedAccounts.AsNoTracking() on wish.LinkedAccountId equals account.Id
            join entry in db.StoreEntries.AsNoTracking() on wish.StoreEntryId equals entry.Id
            where entry.Source == store
            join chosen in db.OwnerStoreCountries.AsNoTracking() on account.OwnerId equals chosen.OwnerId into chosenCountries
            from chosen in chosenCountries.DefaultIfEmpty()
            select new { StoreEntryId = entry.Id, entry.ExternalId, Country = chosen != null ? chosen.Country : defaultCountry }
        join price in db.Prices.AsNoTracking()
            on new { wished.StoreEntryId, wished.Country } equals new { price.StoreEntryId, price.Country } into read
        from price in read.DefaultIfEmpty()
        where price == null
            || price.AskedAt < dueBefore
            || (price.DiscountEndsAt <= now && price.AskedAt < price.DiscountEndsAt)
            || (price.AskedAt <= retryBefore && (price.ReadAt == null || price.ReadAt < dueBefore || price.DiscountEndsAt <= now))
        select new DueEntry { StoreEntryId = wished.StoreEntryId, ExternalId = wished.ExternalId, Country = wished.Country, AskedAt = price == null ? null : price.AskedAt };

    private static GamePrice Of(PriceRow row, DateTimeOffset readAt, IEnumerable<PricePeriodRow> periods)
    {
        StorePrice? price = row is { Currency: { } currency, Final: { } final, Original: { } original, DiscountPercent: { } discount }
            ? new StorePrice(currency, final, original, discount, row.DiscountEndsAt, row.LowestRecent)
            : null;
        if (price is null)
        {
            return new GamePrice(null, row.Free, null, null, null, readAt, row.ReviewPercent, row.ReviewCount);
        }

        PricePeriodRow[] same = [.. periods.Where(period => period.Currency == price.Currency)];
        var lowest = same.Length == 0 ? price.Final : Math.Min(price.Final, same.Min(period => period.Final));
        var lowestAt = same.Where(period => period.Final == lowest)
            .Select(period => period.LastSeenAt)
            .DefaultIfEmpty(readAt)
            .Max();
        var since = same.Where(period => period.EndedAt is null).Select(period => (DateTimeOffset?)period.StartedAt).FirstOrDefault();
        return new GamePrice(price, row.Free, lowest, lowestAt, since, readAt, row.ReviewPercent, row.ReviewCount);
    }

    private sealed class DueEntry
    {
        public Guid StoreEntryId { get; init; }

        public string ExternalId { get; init; } = "";

        public string Country { get; init; } = "";

        public DateTimeOffset? AskedAt { get; init; }
    }
}
