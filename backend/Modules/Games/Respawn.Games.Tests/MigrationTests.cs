using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>The migrations run on a database that already holds a library, as an instance upgraded
/// as it starts does: each one that moves data is reached with the rows it was written
/// for, in the shape the schema had then, and what it made of them is still there at the end.</summary>
public sealed class MigrationTests
{
    private const string Steam = "steam";

    /// <summary>What a store answered, which no migration reads.</summary>
    private const string Payload = "{}";

    /// <summary>Where an IGDB turn starts from: the date long ago the migrations give a game to ask again.</summary>
    private static readonly DateTimeOffset LongAgo = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_library_kept_since_the_first_migration_comes_through_every_one_whole()
    {
        var url = TestDatabase.Fresh(TestDatabase.Name[..^"_test".Length] + "_upgrade_test");
        await using var dataSource = TestDatabase.DataSource(url);
        var options = new DbContextOptionsBuilder<GamesDbContext>();
        GamesDbContext.Configure(options, dataSource);
        await using var db = new GamesDbContext(options.Options);
        var migrator = db.GetService<IMigrator>();

        // Written as each schema knows them, not through today's model: a column added later must not
        // reach back into this test.
        await migrator.MigrateAsync("20261116235339_Games", TestContext.Current.CancellationToken);

        // Two accounts of the instance, each with a Steam account; both own Portal 2 and Portal.
        var (first, second) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        foreach (var (account, steamId) in new[] { (first, "76561190000000001"), (second, "76561190000000002") })
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO games.linked_accounts (id, owner_id, source, external_id, display_name, linked_at)
                VALUES ({account}, {Guid.CreateVersion7()}, {Steam}, {steamId}, 'Before', {Day(1)})
                """, cancellationToken: TestContext.Current.CancellationToken);
        }

        var (portal2Game, portalGame) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var (portal2, portal) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        foreach (var (game, entry, appId, name) in new[] { (portal2Game, portal2, "620", "Portal 2"), (portalGame, portal, "400", "Portal") })
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO games.games (id, name, name_source_entry_id, created_at) VALUES ({game}, {name}, {entry}, {Day(1)})", cancellationToken: TestContext.Current.CancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO games.store_entries (id, game_id, source, external_id, name, created_at)
                VALUES ({entry}, {game}, {Steam}, {appId}, {name}, {Day(1)})
                """, cancellationToken: TestContext.Current.CancellationToken);
        }

        // The readings as they were recorded then: every zero a store said kept as a known total.
        // The first account: a store hiding the playtime on the first day, then saying it; Portal
        // never launched until a reading of the fourth day, which arrived after the fifth's and is
        // poor for Portal 2; the fifth day's says Portal was last played on the fourth's evening.
        var day1 = await ReadingAsync(db, first, Day(1), Day(1), (portal2, 0, null), (portal, 0, null));
        var day2 = await ReadingAsync(db, first, Day(2), Day(2), (portal2, 360000, null), (portal, 0, null));
        var day5 = await ReadingAsync(db, first, Day(5), Day(5), (portal2, 361800, Day(1)), (portal, 2700, Day(4).AddHours(14)));
        var day4 = await ReadingAsync(db, first, Day(4), Day(5).AddHours(1), (portal2, 0, null), (portal, 600, null));
        // The second account: Portal 2 never launched before the sixth day, whatever the first account
        // knew of it.
        var third = await ReadingAsync(db, second, Day(3), Day(3), (portal2, 0, null), (portal, 1800, null));
        var sixth = await ReadingAsync(db, second, Day(6), Day(6), (portal2, 600, null), (portal, 1800, null));

        // Their libraries: Portal was taken out of the first one by a complete reading that left it out,
        // as a reading did then.
        await OwnershipAsync(db, first, portal2, day5, 361800, Day(5), unlistedSince: null);
        await OwnershipAsync(db, first, portal, day5, 2700, Day(5), unlistedSince: Day(3));
        await OwnershipAsync(db, second, portal2, sixth, 600, Day(6), unlistedSince: null);
        await OwnershipAsync(db, second, portal, sixth, 1800, Day(6), unlistedSince: null);

        // Sync: a game taken out comes back, flagged as missing since the same date.
        await migrator.MigrateAsync("20261118143759_Sync", TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.sync_runs (id, linked_account_id, trigger, started_at, finished_at, outcome, snapshot_id)
            VALUES ({Guid.CreateVersion7()}, {first}, 'scheduled', {Day(5)}, {Day(5)}, 'succeeded', {day5})
            """, cancellationToken: TestContext.Current.CancellationToken);

        // A cover its store said the place of, then kept as a file.
        await migrator.MigrateAsync("20261126151948_KeptImages", TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE games.store_entries SET cover_path = '620/library_600x900.jpg', cover_asked_at = {Day(6)} WHERE id = {portal2}", cancellationToken: TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.images (game_id, kind, source, key, content_type, checked_at)
            VALUES ({portal2Game}, 'cover', {Steam}, '620-0123456789abcdef', 'image/jpeg', {Day(6)})
            """, cancellationToken: TestContext.Current.CancellationToken);

        // IGDB asked about both games: it knows Portal 2 and not Portal.
        await migrator.MigrateAsync("20261127091615_IgdbGameData", TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.igdb_games (igdb_id, name, genres, themes, read_at)
            VALUES (72, 'Portal 2', ARRAY['Puzzle'], ARRAY['Science fiction'], {Day(6)})
            """, cancellationToken: TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync($"UPDATE games.store_entries SET igdb_id = 72, igdb_asked_at = {Day(6)} WHERE id = {portal2}", cancellationToken: TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync($"UPDATE games.store_entries SET igdb_asked_at = {Day(6)} WHERE id = {portal}", cancellationToken: TestContext.Current.CancellationToken);

        // IgdbReleaseAndSimilar: the game IGDB knows is due again, dated long ago; the other is not.
        await migrator.MigrateAsync("20261127230333_IgdbReleaseAndSimilar", TestContext.Current.CancellationToken);
        Assert.Equal([LongAgo, Day(6)], await IgdbAskedAtAsync(db, portal2, portal));
        Assert.Equal(
            ["0"],
            await db.Database.SqlQuery<string>($"SELECT cardinality(\"similar\")::text AS \"Value\" FROM games.igdb_games").ToListAsync(cancellationToken: TestContext.Current.CancellationToken));

        // Its next turn read it again, with what it says now.
        await db.Database.ExecuteSqlAsync($"UPDATE games.store_entries SET igdb_asked_at = {Day(7)} WHERE id = {portal2}", cancellationToken: TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE games.igdb_games SET released_on = DATE '2011-04-19', \"similar\" = ARRAY[71]::bigint[], read_at = {Day(7)}", cancellationToken: TestContext.Current.CancellationToken);

        // Heroes: due again for its artworks, which are not known yet.
        await migrator.MigrateAsync("20261129145304_Heroes", TestContext.Current.CancellationToken);
        Assert.Equal([LongAgo, Day(6)], await IgdbAskedAtAsync(db, portal2, portal));

        // Portal 2's tags read before SteamOS was asked about with them: they are due again, and Portal's,
        // never asked, still are for the first time.
        await db.Database.ExecuteSqlAsync($"UPDATE games.store_entries SET tags_asked_at = {Day(7)} WHERE id = {portal2}", cancellationToken: TestContext.Current.CancellationToken);
        await migrator.MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            [LongAgo, null],
            new[] { portal2, portal }.Select(id => db.StoreEntries.AsNoTracking().Single(entry => entry.Id == id).TagsAskedAt));
        Guid[] readings = [day1, day2, day4, day5, third, sixth];

        // KnownZeros: the zeros that said nothing are no longer known totals; the one of a game never
        // launched stays, the second account's too, which the first account's readings say nothing of.
        Assert.Equal(
            [
                (day1, portal2, 0L, null), (day1, portal, 0L, null),
                (day2, portal2, 360000L, 360000L), (day2, portal, 0L, 0L),
                (day4, portal2, 0L, null), (day4, portal, 600L, 600L),
                (day5, portal2, 361800L, 361800L), (day5, portal, 2700L, 2700L),
                (third, portal2, 0L, 0L), (third, portal, 1800L, 1800L),
                (sixth, portal2, 600L, 600L), (sixth, portal, 1800L, 1800L),
            ],
            [
                .. (await db.Observations.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
                    .OrderBy(o => Array.IndexOf(readings, o.SnapshotId))
                    .ThenBy(o => o.StoreEntryId == portal)
                    .Select(o => (o.SnapshotId, o.StoreEntryId, o.PlaytimeSeconds, o.KnownPlaytimeSeconds)),
            ]);
        Assert.Equal(6, await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken));

        // PlaytimeGains: what each reading gained over the one before it, from the totals KnownZeros
        // left; on the day of the last session when the store said it fell between the two.
        Assert.Equal(
            [
                (day4, portal, first, new DateOnly(2026, 11, 4), 600L),
                (day5, portal, first, new DateOnly(2026, 11, 4), 2100L),
                (day5, portal2, first, new DateOnly(2026, 11, 5), 1800L),
                (sixth, portal2, second, new DateOnly(2026, 11, 6), 600L),
            ],
            [
                .. (await db.PlaytimeGains.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
                    .Select(g => (g.SnapshotId, g.StoreEntryId, g.LinkedAccountId, g.Day, g.Seconds))
                    .OrderBy(g => g.Day).ThenBy(g => g.Seconds),
            ]);

        // Sync: the game taken out is back in its library, missing since the day it was taken out;
        // nothing else changed of the libraries.
        Assert.Equal(
            [
                (first, portal2, 361800L, (DateTimeOffset?)null, (DateTimeOffset?)null, Day(5)),
                (first, portal, 2700L, null, Day(3), Day(5)),
                (second, portal2, 600L, null, null, Day(6)),
                (second, portal, 1800L, null, null, Day(6)),
            ],
            [
                .. (await db.Ownerships.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
                    .OrderBy(o => o.LinkedAccountId != first).ThenBy(o => o.StoreEntryId == portal)
                    .Select(o => (o.LinkedAccountId, o.StoreEntryId, o.PlaytimeSeconds, o.UnlistedSince, o.MissingSince, o.AsOf)),
            ]);
        var run = await db.SyncRuns.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((first, day5, false), (run.LinkedAccountId, run.SnapshotId, run.OwnCredential));

        // The kept cover is the game's own; the cover's place and what IGDB said are still there, and
        // the artworks are to be read.
        var image = await db.Images.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((portal2Game, "cover", "", "620-0123456789abcdef"), (image.GameId, image.Kind, image.Slot, image.Key));
        var entries = await db.StoreEntries.AsNoTracking().OrderBy(e => e.ExternalId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            [("400", null, null, Day(6), (string?)null), ("620", "620/library_600x900.jpg", 72L, LongAgo, null)],
            entries.Select(e => (e.ExternalId, e.CoverPath, e.IgdbId, e.IgdbAskedAt, e.HeroPath)).ToArray());
        var igdb = await db.IgdbGames.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            ((DateOnly?)new DateOnly(2011, 4, 19), 71L, false, (string?)null),
            (igdb.ReleasedOn, Assert.Single(igdb.Similar), igdb.ArtworksRead, igdb.ArtworkImageId));
        Assert.Equal(["Puzzle"], igdb.Genres);

        // And back to the first schema, with a cover kept in a slot of its own: the rollback goes
        // through, and the game missing is taken out of its library again, as it was then.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.images (game_id, kind, slot, source, key, content_type, checked_at)
            VALUES ({portal2Game}, 'cover', {Steam}, {Steam}, '620-0123456789abcdef', 'image/jpeg', {Day(6)})
            """, cancellationToken: TestContext.Current.CancellationToken);
        await migrator.MigrateAsync("20261116235339_Games", TestContext.Current.CancellationToken);
        Assert.Equal(
            [(portal, Day(3))],
            (await db.Database.SqlQuery<Unlisted>(
                $"SELECT store_entry_id AS \"Entry\", unlisted_since AS \"Since\" FROM games.ownerships WHERE unlisted_since IS NOT NULL")
                .ToListAsync(cancellationToken: TestContext.Current.CancellationToken))
                .Select(row => (row.Entry, row.Since)));
    }

    /// <summary>A game taken out of a library, as the first schema said it.</summary>
    private sealed class Unlisted
    {
        public Guid Entry { get; init; }

        public DateTimeOffset Since { get; init; }
    }

    /// <summary>A complete reading of a library as the first schema kept it, each game with the total its
    /// store gave, in seconds, and when it said the game was last played. Returns the reading.</summary>
    private static async Task<Guid> ReadingAsync(
        GamesDbContext db, Guid account, DateTimeOffset takenAt, DateTimeOffset recordedAt, params (Guid Entry, long Seconds, DateTimeOffset? LastPlayed)[] games)
    {
        var snapshot = Guid.CreateVersion7();
        var owner = await db.Database
            .SqlQuery<Guid>($"SELECT owner_id AS \"Value\" FROM games.linked_accounts WHERE id = {account}")
            .SingleAsync();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.raw_snapshots (id, source, kind, taken_at, recorded_at, owner_id, linked_account_id, complete, payload)
            VALUES ({snapshot}, {Steam}, 'owned-games', {takenAt}, {recordedAt}, {owner}, {account}, TRUE, {Payload})
            """);
        foreach (var (entry, seconds, lastPlayed) in games)
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO games.observations (snapshot_id, store_entry_id, playtime_seconds, known_playtime_seconds, last_played_at)
                VALUES ({snapshot}, {entry}, {seconds}, {seconds}, {lastPlayed})
                """);
        }

        return snapshot;
    }

    private static Task<int> OwnershipAsync(
        GamesDbContext db, Guid account, Guid entry, Guid snapshot, long seconds, DateTimeOffset asOf, DateTimeOffset? unlistedSince) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO games.ownerships (linked_account_id, store_entry_id, playtime_seconds, first_seen_at, as_of, snapshot_id, unlisted_since)
            VALUES ({account}, {entry}, {seconds}, {Day(1)}, {asOf}, {snapshot}, {unlistedSince})
            """);

    /// <summary>When IGDB was last asked about each store entry, in the order given.</summary>
    private static async Task<DateTimeOffset?[]> IgdbAskedAtAsync(GamesDbContext db, params Guid[] entries)
    {
        var asked = new List<DateTimeOffset?>();
        foreach (var entry in entries)
        {
            asked.Add(await db.Database
                .SqlQuery<DateTimeOffset?>($"SELECT igdb_asked_at AS \"Value\" FROM games.store_entries WHERE id = {entry}")
                .SingleAsync());
        }

        return [.. asked];
    }
}
