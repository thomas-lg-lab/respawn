using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Ports;
using Respawn.Games.Steam;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>The import of the past from Steam's Year in Review, and the years it lets an owner see. Steam
/// answers from memory, and the clock is the test's: a turn of the import is run by hand, as the app's
/// timer would.</summary>
public sealed class YearReviewTests
{
    /// <summary>A moment of 2026: the reviews asked for are those of 2022 to 2025.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_connector_reads_the_months_of_a_recorded_review()
    {
        var steam = new FakeSteam { Body = FakeSteam.Recorded("year-in-review-2024.json") };
        await using var app = await StartAsync(steam, new TestClock { Now = Now });

        var reading = await Source(app).ReadYearAsync(SteamId, 2024, credential: null, TestContext.Current.CancellationToken);

        Assert.True(reading.Exists);
        Assert.Equal((2024, "year-in-review"), (reading.Year, reading.Kind));
        Assert.Equal(FakeSteam.Recorded("year-in-review-2024.json"), reading.Payload);
        Assert.Equal(
            [
                ("620", new DateOnly(2024, 1, 1), 5400L, 3),
                ("220", new DateOnly(2024, 1, 1), 3600L, 2),
                ("620", new DateOnly(2024, 3, 1), 1800L, 1),
                ("70", new DateOnly(2024, 3, 1), 900L, 1),
            ],
            reading.Months.Select(month => (month.ExternalId, month.Month, (long)month.Playtime.TotalSeconds, month.Sessions)).ToArray());

        // The method, the account and the year in the address, and the key in a header only.
        var (address, key) = Assert.Single(steam.Requests);
        Assert.Equal("/ISaleFeatureService/GetUserYearInReview/v1/", address.AbsolutePath);
        Assert.Equal($"?steamid={SteamId}&year=2024&format=json", address.Query);
        Assert.Equal(FakeSteam.Key, key);

        // A year Steam has not reviewed: an empty response, which is no failure.
        steam.Body = FakeSteam.Recorded("year-in-review-none.json");
        var none = await Source(app).ReadYearAsync(SteamId, 2026, credential: null, TestContext.Current.CancellationToken);
        Assert.False(none.Exists);
        Assert.Empty(none.Months);
    }

    [Fact]
    public async Task An_answer_for_another_year_or_with_a_month_of_another_year_is_unreadable()
    {
        var steam = new FakeSteam { Body = FakeSteam.Recorded("year-in-review-2024.json") };
        await using var app = await StartAsync(steam, new TestClock { Now = Now });

        var other = await Assert.ThrowsAsync<SourceException>(() => Source(app).ReadYearAsync(SteamId, 2023, null, TestContext.Current.CancellationToken));
        Assert.Equal(SourceError.Unreadable, other.Error);

        steam.Body = Review(2024, (new DateOnly(2025, 1, 1), 620, 600, 1));
        var stray = await Assert.ThrowsAsync<SourceException>(() => Source(app).ReadYearAsync(SteamId, 2024, null, TestContext.Current.CancellationToken));
        Assert.Equal(SourceError.Unreadable, stray.Error);

        steam.Body = "{\"response\":{\"stats\":{\"year\":2024,\"playtime_stats\":{\"months\":[{\"rtime_month\":\"x\",\"appid\":[]}]}}}}";
        Assert.Equal(SourceError.Unreadable, (await Assert.ThrowsAsync<SourceException>(() => Source(app).ReadYearAsync(SteamId, 2024, null, TestContext.Current.CancellationToken))).Error);

        // A total with no month of it: not a year with nothing played.
        steam.Body = "{\"response\":{\"stats\":{\"year\":2024,\"playtime_stats\":{\"total_stats\":{\"total_playtime_seconds\":3600}}}}}";
        Assert.Equal(SourceError.Unreadable, (await Assert.ThrowsAsync<SourceException>(() => Source(app).ReadYearAsync(SteamId, 2024, null, TestContext.Current.CancellationToken))).Error);

        // Not a SteamID: nothing is asked.
        var before = steam.Requests.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => Source(app).ReadYearAsync("not-a-steam-id", 2024, null, TestContext.Current.CancellationToken));
        Assert.Equal(before, steam.Requests.Count);
    }

    [Fact]
    public async Task What_cannot_be_placed_is_skipped_rather_than_costing_the_year()
    {
        // Every field of Steam's messages is optional: a month with no date, a game with no id or no
        // figures, a game with no session count.
        var steam = new FakeSteam
        {
            Body = """
                {"response":{"stats":{"year":2024,"playtime_stats":{"months":[
                  {"stats":{"total_playtime_seconds":60}},
                  {"rtime_month":1706774400,"appid":[
                    {"stats":{"total_playtime_seconds":60}},
                    {"appid":70,"rtime_first_played":1706774400},
                    {"appid":620,"stats":{"total_playtime_seconds":600}}]}]}}}}
                """,
        };
        await using var app = await StartAsync(steam, new TestClock { Now = Now });

        var reading = await Source(app).ReadYearAsync(SteamId, 2024, null, TestContext.Current.CancellationToken);

        Assert.Equal(
            [("620", new DateOnly(2024, 2, 1), 600L, 0)],
            reading.Months.Select(month => (month.ExternalId, month.Month, (long)month.Playtime.TotalSeconds, month.Sessions)).ToArray());
    }

    [Fact]
    public async Task A_linked_account_gets_the_years_steam_reviewed_and_the_others_on_a_later_day()
    {
        // January: the review of the last year may still come; the years before are settled.
        var clock = new TestClock { Now = new DateTimeOffset(2026, 1, 10, 6, 0, 0, TimeSpan.Zero) };
        var reviews = new Dictionary<int, string> { [2024] = FakeSteam.Recorded("year-in-review-2024.json") };
        var steam = new FakeSteam { BodyFor = address => ReviewFor(address, reviews) };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // Its first sync ended: due at once.
        Assert.Equal([account], await DueAsync(app));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(
            ["2022", "2023", "2024", "2025"],
            steam.Requests.Select(request => Year(request.Address)).ToArray());

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            // 2022 and 2023 have no review and are settled: kept, with nothing played. 2025 may still come.
            var kept = await db.YearReviews.AsNoTracking().OrderBy(r => r.Year).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal([2022, 2023, 2024], kept.Select(r => r.Year));
            Assert.All(kept, r => Assert.Equal(account, r.LinkedAccountId));
            var review = kept[2];

            // The answer kept whole, as a snapshot of the account.
            var snapshot = await db.RawSnapshots.AsNoTracking().SingleAsync(s => s.Id == review.SnapshotId, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(("steam", "year-in-review", account, true), (snapshot.Source, snapshot.Kind, snapshot.LinkedAccountId!.Value, snapshot.Complete));
            Assert.Equal(reviews[2024], snapshot.Payload);

            // Its months, by store entry; the games the catalogue did not know are in it now, unnamed.
            var entries = await db.StoreEntries.AsNoTracking().ToDictionaryAsync(e => e.Id, cancellationToken: TestContext.Current.CancellationToken);
            var months = await db.MonthlyPlaytime.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(3, await db.RawSnapshots.AsNoTracking().CountAsync(s => s.Kind == "year-in-review", cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(
                [("220", "2024-01", 3600L, 2), ("620", "2024-01", 5400L, 3), ("620", "2024-03", 1800L, 1), ("70", "2024-03", 900L, 1)],
                months
                    .Select(month => (entries[month.StoreEntryId].ExternalId, month.Month.ToString("yyyy-MM"), month.PlaytimeSeconds, month.Sessions))
                    .OrderBy(month => month.Item2).ThenBy(month => month.ExternalId, StringComparer.Ordinal)
                    .ToArray());
            Assert.All(months, month => Assert.Equal(snapshot.Id, month.SnapshotId));
            Assert.All(entries.Values, entry => Assert.Null(entry.Name));

            // No library comes of it: a review says what was played, not what is owned.
            Assert.Empty(await db.Ownerships.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        }

        // Tried today: the years still missing wait for the next day.
        clock.Advance(TimeSpan.FromHours(20));
        Assert.Empty(await DueAsync(app));
        Assert.Equal(0, await TurnAsync(app));

        // The next day Steam has made the review of 2025: only the years missing are asked.
        reviews[2025] = Review(2025, (new DateOnly(2025, 6, 1), 620, 7200, 2));
        clock.Advance(TimeSpan.FromHours(5));
        Assert.Equal([account], await DueAsync(app));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(
            ["2022", "2023", "2024", "2025", "2025"],
            steam.Requests.Select(request => Year(request.Address)).ToArray());
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            Assert.Equal([2022, 2023, 2024, 2025], await db.YearReviews.AsNoTracking().Select(r => r.Year).OrderBy(year => year).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        }

        // Nothing left to ask.
        clock.NextDay();
        Assert.Empty(await DueAsync(app));
    }

    [Fact]
    public async Task A_review_that_cannot_be_read_stops_the_import_and_leaves_the_sync_alone()
    {
        var clock = new TestClock { Now = Now };
        var library = "{\"response\":{\"game_count\":1,\"games\":[{\"appid\":620,\"name\":\"Portal 2\",\"playtime_forever\":90}]}}";
        var refused = true;
        var steam = new FakeSteam
        {
            BodyFor = address => address.AbsolutePath.Contains("GetOwnedGames", StringComparison.Ordinal) ? library : null,
        };
        steam.Before = () =>
        {
            steam.Status = refused && steam.Requests[^1].Address.AbsolutePath.Contains("YearInReview", StringComparison.Ordinal)
                ? HttpStatusCode.ServiceUnavailable
                : HttpStatusCode.OK;
            return Task.CompletedTask;
        };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await Fixtures.LinkAsync(app, browser);

        // The first year fails: the next ones are not asked, and nothing is kept.
        YearImport? import;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            import = await scope.ServiceProvider.GetRequiredService<IYearReviewService>().ImportAsync(account, TestContext.Current.CancellationToken);
        }

        Assert.NotNull(import);
        Assert.Equal((SourceError.Unavailable, 0), (import.Error, import.Imported.Count));
        Assert.Single(steam.Requests);

        // The sync of the day goes on as if nothing happened.
        Assert.Equal(1, await SyncTurnAsync(app));
        var game = Assert.Single((await browser.GetAsync("/api/v1/library", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("games").EnumerateArray());
        Assert.Equal("Portal 2", game.GetProperty("name").GetString());

        // Not asked again the same day; the next day, Steam answers.
        Assert.Empty(await DueAsync(app));
        refused = false;
        steam.BodyFor = address => address.AbsolutePath.Contains("GetOwnedGames", StringComparison.Ordinal)
            ? library
            : Year(address) == "2023" ? Review(2023, (new DateOnly(2023, 2, 1), 620, 600, 1)) : FakeSteam.Recorded("year-in-review-none.json");
        clock.NextDay();
        Assert.Equal(1, await TurnAsync(app));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            Assert.Equal([2022, 2023, 2024, 2025], await db.YearReviews.AsNoTracking().Select(r => r.Year).OrderBy(year => year).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
            Assert.Single(await db.MonthlyPlaytime.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task The_years_come_from_the_reviews_then_from_the_readings()
    {
        var clock = new TestClock { Now = Now };
        var steam = new FakeSteam
        {
            BodyFor = address => ReviewFor(address, new() { [2024] = FakeSteam.Recorded("year-in-review-2024.json"), [2025] = Review(2025) }),
        };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await browser.GetAsync("/api/v1/library/years", TestContext.Current.CancellationToken).RefusalAsync());

        var account = await LinkAsync(app, browser);
        Assert.Empty(await YearsAsync(browser));

        // Two readings in November 2026: an hour of Portal 2 between them.
        await RecordAsync(app, account, Day(1), ("620", "Portal 2", 90));
        await RecordAsync(app, account, Day(2), ("620", "Portal 2", 150));
        Assert.Equal(
            [(2026, 3600L, "readings", "2026-11-01", "2026-11-28", false)],
            await YearsAsync(browser));

        // The reviews: 2024 with its 3 h 15 min, Half-Life counted though the library does not own it, and
        // 2025 reviewed with nothing played. Steam has none of 2022 and 2023, which are settled: nothing
        // was played on that account then.
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(
            [
                (2022, 0L, "review", "2022-01-01", "2022-12-31", true),
                (2023, 0L, "review", "2023-01-01", "2023-12-31", true),
                (2024, 11700L, "review", "2024-01-01", "2024-12-31", true),
                (2025, 0L, "review", "2025-01-01", "2025-12-31", true),
                (2026, 3600L, "readings", "2026-11-01", "2026-11-28", false),
            ],
            await YearsAsync(browser));

        // Another owner of the same games sees nothing of it: no review, and of the readings only its own,
        // one so far, which counts no time.
        using var other = await OtherAccountAsync(app, withSameLibrary: true);
        Assert.Equal([(2026, 0L, "readings", "2026-11-28", "2026-11-28", false)], await YearsAsync(other));
    }

    [Fact]
    public async Task A_store_that_shows_nothing_of_an_account_is_not_taken_at_its_word()
    {
        var clock = new TestClock { Now = Now };
        var reviews = new Dictionary<int, string>();
        var steam = new FakeSteam { BodyFor = address => ReviewFor(address, reviews) };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await Fixtures.LinkAsync(app, browser);

        // Never synced: nothing says yet whether Steam shows this account.
        Assert.Empty(await DueAsync(app));

        // A profile made private: no library, and no review either. No year is kept as not played,
        // settled as they all are.
        await SyncedAsync(app, account, SyncOutcome.NothingVisible);
        Assert.Equal([account], await DueAsync(app));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(4, steam.Requests.Count);
        Assert.Empty(await KeptYearsAsync(app));

        // The profile is opened: the next day, what Steam has is imported, and what it still has not
        // is nothing played.
        clock.NextDay();
        await SyncedAsync(app, account, SyncOutcome.Succeeded);
        reviews[2024] = FakeSteam.Recorded("year-in-review-2024.json");
        Assert.Equal(1, await TurnAsync(app));
        int[] all = [2022, 2023, 2024, 2025];
        Assert.Equal(all, await KeptYearsAsync(app));
    }

    [Fact]
    public async Task An_empty_answer_counts_only_with_the_access_that_read_the_library()
    {
        var clock = new TestClock { Now = Now };
        var steam = new FakeSteam { BodyFor = address => ReviewFor(address, []) };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // The last sync read the library with the owner's own key, which is gone since: what the
        // instance's key is answered says nothing of the account.
        await SyncedAsync(app, account, SyncOutcome.Succeeded, ownCredential: true);
        Assert.Equal(1, await TurnAsync(app));
        Assert.Empty(await KeptYearsAsync(app));
    }

    [Fact]
    public async Task A_year_before_the_readings_is_counted_from_the_accounts_that_have_a_review()
    {
        var clock = new TestClock { Now = Now };
        var steam = new FakeSteam { BodyFor = address => ReviewFor(address, new() { [2024] = FakeSteam.Recorded("year-in-review-2024.json") }) };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var first = await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync(app));
        (int, long, string, string, string, bool)[] alone =
        [
            (2022, 0L, "review", "2022-01-01", "2022-12-31", true),
            (2023, 0L, "review", "2023-01-01", "2023-12-31", true),
            (2024, 11700L, "review", "2024-01-01", "2024-12-31", true),
            (2025, 0L, "review", "2025-01-01", "2025-12-31", true),
        ];
        Assert.Equal(alone, await YearsAsync(browser));

        // A second Steam account whose reviews are not there, not yet or never (a key refused, a
        // profile Steam does not show): nothing else can tell these years, the first account's stay.
        var owner = await OwnerAsync(app, first);
        var second = (await UseAsync(app, library => library.LinkAccountAsync(owner, "steam", "76561190000000002", null, default))).Id;
        Assert.Equal(alone, await YearsAsync(browser));

        // Once they are, the two reviews add up.
        await SyncedAsync(app, second, SyncOutcome.Succeeded);
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(
            [
                (2022, 0L, "review", "2022-01-01", "2022-12-31", true),
                (2023, 0L, "review", "2023-01-01", "2023-12-31", true),
                (2024, 23400L, "review", "2024-01-01", "2024-12-31", true),
                (2025, 0L, "review", "2025-01-01", "2025-12-31", true),
            ],
            await YearsAsync(browser));
    }

    [Fact]
    public async Task A_year_the_readings_reach_is_the_reviews_only_when_every_linked_account_has_one()
    {
        // February 2027: the review of 2026 is there for one account, and the readings started in 2026.
        var clock = new TestClock { Now = new DateTimeOffset(2027, 2, 10, 6, 0, 0, TimeSpan.Zero) };
        var steam = new FakeSteam
        {
            BodyFor = address => ReviewFor(address, new() { [2026] = Review(2026, (new DateOnly(2026, 3, 1), 620, 7200, 2)) }),
        };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var first = await LinkAsync(app, browser);
        await RecordAsync(app, first, Day(1), ("620", "Portal 2", 90));
        await RecordAsync(app, first, Day(2), ("620", "Portal 2", 150));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Contains((2026, 7200L, "review", "2026-01-01", "2026-12-31", true), await YearsAsync(browser));

        // A second account with no review of 2026: part from a review and part from readings would not
        // count the same games, so the year is the readings', from the first one.
        var owner = await OwnerAsync(app, first);
        await UseAsync(app, library => library.LinkAccountAsync(owner, "steam", "76561190000000002", null, default));
        Assert.Contains((2026, 3600L, "readings", "2026-11-01", "2026-12-31", false), await YearsAsync(browser));
    }

    [Fact]
    public async Task An_empty_review_of_a_year_the_readings_counted_does_not_hide_what_they_counted()
    {
        // February 2027: Steam has no review of 2026 for the account, whose readings counted an hour in 2026.
        var clock = new TestClock { Now = new DateTimeOffset(2027, 2, 10, 6, 0, 0, TimeSpan.Zero) };
        var steam = new FakeSteam { BodyFor = address => ReviewFor(address, []) };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await RecordAsync(app, account, Day(1), ("620", "Portal 2", 90));
        await RecordAsync(app, account, Day(2), ("620", "Portal 2", 150));
        Assert.Contains((2026, 3600L, "readings", "2026-11-01", "2026-12-31", false), await YearsAsync(browser));

        Assert.Equal(1, await TurnAsync(app));

        Assert.Contains(2026, await KeptYearsAsync(app));
        Assert.Contains((2026, 3600L, "readings", "2026-11-01", "2026-12-31", false), await YearsAsync(browser));
    }

    [Fact]
    public async Task An_empty_review_of_one_account_does_not_hide_what_its_readings_counted()
    {
        // February 2027: the first account's review of 2026 says two hours; the second's says nothing,
        // while its readings counted an hour in 2026.
        var clock = new TestClock { Now = new DateTimeOffset(2027, 2, 10, 6, 0, 0, TimeSpan.Zero) };
        var steam = new FakeSteam { BodyFor = address => FirstAccountPlayed2026(address) };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var first = await LinkAsync(app, browser);
        var owner = await OwnerAsync(app, first);
        var second = (await UseAsync(app, library => library.LinkAccountAsync(owner, "steam", OtherSteamId, null, default))).Id;
        await SyncedAsync(app, second, SyncOutcome.Succeeded);
        await RecordAsync(app, second, Day(1), ("620", "Portal 2", 90));
        await RecordAsync(app, second, Day(2), ("620", "Portal 2", 150));

        Assert.Equal(2, await TurnAsync(app));

        Assert.Contains((2026, 3600L, "readings", "2026-11-01", "2026-12-31", false), await YearsAsync(browser));
    }

    [Fact]
    public async Task An_empty_review_of_an_account_its_readings_found_unplayed_is_taken_at_its_word()
    {
        // February 2027: the first account's review of 2026 says two hours; the second's says nothing,
        // and its readings counted nothing either.
        var clock = new TestClock { Now = new DateTimeOffset(2027, 2, 10, 6, 0, 0, TimeSpan.Zero) };
        var steam = new FakeSteam { BodyFor = address => FirstAccountPlayed2026(address) };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var first = await LinkAsync(app, browser);
        await RecordAsync(app, first, Day(1), ("620", "Portal 2", 90));
        await RecordAsync(app, first, Day(2), ("620", "Portal 2", 150));
        var owner = await OwnerAsync(app, first);
        var second = (await UseAsync(app, library => library.LinkAccountAsync(owner, "steam", OtherSteamId, null, default))).Id;
        await SyncedAsync(app, second, SyncOutcome.Succeeded);

        Assert.Equal(2, await TurnAsync(app));

        Assert.Contains((2026, 7200L, "review", "2026-01-01", "2026-12-31", true), await YearsAsync(browser));
    }

    [Fact]
    public async Task Unlinking_forgets_the_reviews()
    {
        var steam = new FakeSteam { BodyFor = address => ReviewFor(address, new() { [2024] = FakeSteam.Recorded("year-in-review-2024.json") }) };
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync(app));

        await UseAsync(app, async library =>
        {
            await library.UnlinkAccountAsync(await OwnerAsync(app, account), account, default);
            return true;
        });

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Empty(await db.YearReviews.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(await db.MonthlyPlaytime.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(await db.RawSnapshots.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(await YearsAsync(browser));
    }

    [Fact]
    public async Task The_description_says_what_the_years_answer()
    {
        await using var app = await StartAsync(new FakeSteam(), new TestClock { Now = Now });
        using var browser = app.Browser();
        var api = await ApiDescription.ReadAsync(browser);

        Assert.Equal(["200", "401"], api.Statuses("/api/v1/library/years"));
        Assert.Equal(["years"], api.Fields("LibraryYearsResponse"));
        Assert.Equal(["year", "seconds", "source", "first_day", "last_day", "whole"], api.Fields("YearResponse"));
        Assert.Equal("date", api.Format("YearResponse", "first_day"));
    }

    /// <summary>Steam's review of a year, in Steam's shape: each item a month, an app id, seconds and
    /// sessions. With none, a year reviewed with nothing played.</summary>
    private static string Review(int year, params (DateOnly Month, int AppId, int Seconds, int Sessions)[] items) =>
        JsonSerializer.Serialize(new
        {
            response = new
            {
                stats = new
                {
                    account_id = 1,
                    year,
                    playtime_stats = new
                    {
                        months = items.GroupBy(item => item.Month).Select(month => new
                        {
                            // Midnight in Steam's Pacific time.
                            rtime_month = new DateTimeOffset(month.Key.Year, month.Key.Month, 1, 8, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
                            appid = month.Select(item => new
                            {
                                appid = item.AppId,
                                stats = new { total_playtime_seconds = item.Seconds, total_sessions = item.Sessions },
                            }),
                        }),
                    },
                },
            },
        });

    /// <summary>Steam answering a review from those given, by year, and nothing for the others.</summary>
    private static string? ReviewFor(Uri address, Dictionary<int, string> reviews) =>
        address.AbsolutePath.Contains("GetUserYearInReview", StringComparison.Ordinal)
            ? reviews.GetValueOrDefault(int.Parse(Year(address), System.Globalization.CultureInfo.InvariantCulture))
                ?? FakeSteam.Recorded("year-in-review-none.json")
            : null;

    /// <summary>Steam answering two hours of 2026 for the first account, and nothing for every other
    /// year or account.</summary>
    private static string? FirstAccountPlayed2026(Uri address) =>
        address.Query.Contains($"steamid={SteamId}&", StringComparison.Ordinal)
            ? ReviewFor(address, new() { [2026] = Review(2026, (new DateOnly(2026, 3, 1), 620, 7200, 2)) })
            : ReviewFor(address, []);

    private static string Year(Uri address) =>
        address.Query.TrimStart('?').Split('&').Single(part => part.StartsWith("year=", StringComparison.Ordinal))["year=".Length..];

    private static Task<TestApp> StartAsync(FakeSteam steam, TestClock clock) =>
        steam.StartAppAsync(services: services => services.AddSingleton<TimeProvider>(clock));

    private static IYearReviewSource Source(TestApp app) => app.Services.GetRequiredService<IYearReviewSource>();

    /// <summary>A Steam account linked to a new owner, its first sync ended: Steam shows its library.</summary>
    private static async Task<Guid> LinkAsync(TestApp app, HttpClient browser)
    {
        var account = await Fixtures.LinkAsync(app, browser);
        await SyncedAsync(app, account, SyncOutcome.Succeeded);
        return account;
    }

    /// <summary>A sync of the account that ended now, as the schedule would keep it, Steam not asked.</summary>
    private static async Task SyncedAsync(TestApp app, Guid account, SyncOutcome outcome, bool ownCredential = false)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        await scope.ServiceProvider.GetRequiredService<ISyncRunStore>().AddAsync(
            new SyncRun(Guid.CreateVersion7(), account, SyncTrigger.Scheduled, now, now, outcome, OwnCredential: ownCredential),
            default);
    }

    private static async Task<int[]> KeptYearsAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        return await db.YearReviews.AsNoTracking().Select(review => review.Year).OrderBy(year => year).ToArrayAsync();
    }

    /// <summary>One turn of the import, as the app's timer runs it. Returns how many imports ended.</summary>
    private static Task<int> TurnAsync(TestApp app) =>
        TurnAsync<YearReviewScheduler>(app);

    private static Task<int> SyncTurnAsync(TestApp app) =>
        TurnAsync<SyncScheduler>(app);

    private static async Task<IReadOnlyList<Guid>> DueAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IYearReviewService>().GetDueAsync(default);
    }

    private static async Task<(int Year, long Seconds, string Source, string FirstDay, string LastDay, bool Whole)[]> YearsAsync(HttpClient browser) =>
        [
            .. (await browser.GetAsync("/api/v1/library/years").JsonAsync()).GetProperty("years").EnumerateArray().Select(year => (
                year.GetProperty("year").GetInt32(),
                year.GetProperty("seconds").GetInt64(),
                year.GetProperty("source").GetString()!,
                year.GetProperty("first_day").GetString()!,
                year.GetProperty("last_day").GetString()!,
                year.GetProperty("whole").GetBoolean())),
        ];
}
