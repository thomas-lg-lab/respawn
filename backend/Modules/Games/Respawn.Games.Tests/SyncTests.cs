using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Ports;
using Respawn.Games.Tests.Support;
using Respawn.SharedKernel;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>The sync: a linked account's library read from its store once a day, and when its owner
/// asks. Steam answers from memory, and the clock is the test's: a turn of the schedule is run by
/// hand, as the app's timer would.</summary>
public sealed class SyncTests
{
    [Fact]
    public async Task Two_days_give_two_snapshots_and_a_playtime_difference()
    {
        var (steam, clock) = (new FakeSteam { Body = Library((620, "Portal 2", 90), (400, "Portal", 30)) }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // Linked a moment ago: due at once, without waiting for the next day.
        Assert.Equal([account], await DueAsync(app));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal([("Portal", 1800L), ("Portal 2", 5400L)], await PlaytimesAsync(browser));

        // The reading of the day is made: the later turns of that day ask Steam nothing.
        clock.Advance(TimeSpan.FromHours(5));
        Assert.Empty(await DueAsync(app));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Single(steam.Requests);

        // The next day, an hour of Portal 2 later.
        steam.Body = Library((620, "Portal 2", 150), (400, "Portal", 30));
        clock.NextDay();
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal([("Portal", 1800L), ("Portal 2", 9000L)], await PlaytimesAsync(browser));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var snapshots = await db.RawSnapshots.AsNoTracking().OrderBy(s => s.TakenAt).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, snapshots.Count);
        Assert.Equal(TimeSpan.FromHours(29), snapshots[1].TakenAt - snapshots[0].TakenAt);
        Assert.NotEqual(snapshots[0].Payload, snapshots[1].Payload);

        // The history: what each day's answer said of the game, and the hour between the two.
        var portal2 = (await db.StoreEntries.AsNoTracking().SingleAsync(e => e.ExternalId == "620", cancellationToken: TestContext.Current.CancellationToken)).Id;
        var said = await db.Observations.AsNoTracking().Where(o => o.StoreEntryId == portal2).ToDictionaryAsync(o => o.SnapshotId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3600L, said[snapshots[1].Id].KnownPlaytimeSeconds - said[snapshots[0].Id].KnownPlaytimeSeconds);

        // And the two runs, each with its answer.
        var runs = await db.SyncRuns.AsNoTracking().OrderBy(r => r.StartedAt).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            [("scheduled", "succeeded", null, snapshots[0].Id), ("scheduled", "succeeded", null, snapshots[1].Id)],
            runs.Select(run => (run.Trigger, run.Outcome, run.Error, run.SnapshotId!.Value)).ToArray());
        Assert.All(runs, run => Assert.Equal(account, run.LinkedAccountId));

        // With the instance's key: the owner gave none of their own.
        Assert.All(steam.Requests, request => Assert.Equal(FakeSteam.Key, request.Key));
    }

    [Fact]
    public async Task The_accounts_are_answered_with_the_time_of_the_api()
    {
        // A client's clock may be off: how long ago an account was linked is told on the API's own.
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        clock.Advance(TimeSpan.FromMinutes(20));

        var answer = await browser.GetAsync("/api/v1/linked-accounts", TestContext.Current.CancellationToken).JsonAsync();
        var account = Assert.Single(answer.GetProperty("accounts").EnumerateArray());
        var answeredAt = answer.GetProperty("answered_at").GetDateTimeOffset();
        Assert.Equal(clock.Now, answeredAt);
        // The database keeps microseconds, the clock ticks.
        Assert.Equal(answeredAt.AddMinutes(-20), account.GetProperty("linked_at").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task A_day_of_the_sync_starts_in_the_small_hours()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        var day = SyncSchedule.DayOf(clock.Now);
        Assert.Equal(SyncSchedule.DayStartsAt, day.TimeOfDay);

        // Read late in the evening: not again at midnight, and again once the next day has started.
        clock.Now = day.AddHours(19);
        Assert.Equal(1, await TurnAsync(app));
        clock.Now = day.AddHours(23).AddMinutes(59);
        Assert.Empty(await DueAsync(app));
        clock.Now = day.AddDays(1);
        Assert.Equal([account], await DueAsync(app));

        // The app was stopped for three days: one reading when it is back, not three.
        clock.Now = day.AddDays(4).AddHours(2);
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(2, steam.Requests.Count);
    }

    [Fact]
    public async Task Every_linked_account_is_read_the_earliest_link_first()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var first = app.Browser();
        using var second = app.Browser();
        var one = await LinkAsync(app, first, SteamId);
        clock.Advance(TimeSpan.FromMinutes(1));
        TestDatabase.OpenRegistration();
        var two = await LinkAsync(app, second, "76561190000000002", "second@example.org");

        Assert.Equal([one, two], await DueAsync(app));
        Assert.Equal(2, await TurnAsync(app));
        Assert.Equal(
            ["steamid=" + SteamId, "steamid=76561190000000002"],
            steam.Requests.Select(request => request.Address.Query.TrimStart('?').Split('&')[0]));
        Assert.Empty(await DueAsync(app));
    }

    [Fact]
    public async Task Sync_now_reads_the_library_at_once()
    {
        var (steam, clock) = (new FakeSteam { Body = Library((620, "Portal 2", 90)) }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        var before = clock.Now;

        var answer = await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var run = await answer.JsonAsync();
        Assert.Equal(
            (account, "manual", "succeeded", JsonValueKind.Null),
            (run.GetProperty("linked_account_id").GetGuid(), run.GetProperty("trigger").GetString(), run.GetProperty("outcome").GetString(), run.GetProperty("error").ValueKind));
        Assert.Equal((before, before), (run.GetProperty("started_at").GetDateTimeOffset(), run.GetProperty("finished_at").GetDateTimeOffset()));
        Assert.Equal([("Portal 2", 5400L)], await PlaytimesAsync(browser));

        // Pressed again at once: Steam is not asked again.
        clock.Advance(TimeSpan.FromSeconds(30));
        var tooSoon = await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);
        Assert.Equal("60", tooSoon.Headers.RetryAfter?.ToString());
        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_requests"), await Task.FromResult(tooSoon).RefusalAsync());
        Assert.Single(steam.Requests);

        // A minute later it is.
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.OK, await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(2, steam.Requests.Count);

        // It does not stand for the reading of the day, which is still to make.
        Assert.Equal([account], await DueAsync(app));
    }

    [Fact]
    public async Task Sync_now_is_for_the_owner_of_the_linked_account()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        using var other = app.Browser();
        using var nobody = app.Browser();
        var mine = await LinkAsync(app, browser);
        TestDatabase.OpenRegistration();
        await other.RegisterAsync("other@example.org", "Other");

        Assert.Equal(
            (HttpStatusCode.Unauthorized, "not_signed_in"),
            await nobody.PostAsync($"/api/v1/linked-accounts/{mine}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        // Someone else's and one that does not exist are not told apart.
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_linked_account"),
            await other.PostAsync($"/api/v1/linked-accounts/{mine}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_linked_account"),
            await browser.PostAsync($"/api/v1/linked-accounts/{Guid.NewGuid()}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        // A page of another site cannot ask in the visitor's name.
        using var forged = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/linked-accounts/{mine}/sync");
        forged.Headers.Add("Sec-Fetch-Site", "cross-site");
        Assert.Equal((HttpStatusCode.Forbidden, "cross_site_request"), await browser.SendAsync(forged, TestContext.Current.CancellationToken).RefusalAsync());

        Assert.Empty(steam.Requests);
    }

    [Fact]
    public async Task A_linked_account_is_read_by_one_sync_at_a_time()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // A sync of that account is on its way.
        var turn = app.Services.GetRequiredService<SyncGate>().TryTake(account);
        Assert.NotNull(turn);

        Assert.Equal(
            (HttpStatusCode.Conflict, "sync_in_progress"),
            await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(0, await TurnAsync(app));
        Assert.Empty(steam.Requests);

        // Once it has ended, the turn that follows makes the reading.
        turn.Dispose();
        Assert.Equal(1, await TurnAsync(app));
    }

    [Fact]
    public async Task A_profile_that_shows_nothing_is_not_a_successful_sync()
    {
        var (steam, clock) = (new FakeSteam { Body = Library((620, "Portal 2", 90)) }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync(app));

        // Game details made private: Steam answers, and lists nothing.
        steam.Body = FakeSteam.Recorded("owned-games-private.json");
        clock.NextDay();
        Assert.Equal(1, await TurnAsync(app));
        clock.Advance(TimeSpan.FromMinutes(2));
        var asked = await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("nothing_visible", JsonValueKind.Null), (asked.GetProperty("outcome").GetString(), asked.GetProperty("error").ValueKind));

        // The library is as it was, the answers are kept, and the runs say what happened.
        Assert.Equal([("Portal 2", 5400L)], await PlaytimesAsync(browser));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Equal(3, await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        var runs = await db.SyncRuns.AsNoTracking().OrderBy(r => r.StartedAt).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            [("scheduled", "succeeded"), ("scheduled", "nothing_visible"), ("manual", "nothing_visible")],
            runs.Select(run => (run.Trigger, run.Outcome)).ToArray());
        Assert.All(runs, run => Assert.NotNull(run.SnapshotId));

        // Steam did answer: the day's reading is made, and is not made again before the next day.
        clock.Advance(TimeSpan.FromHours(3));
        Assert.Empty(await DueAsync(app));
        clock.NextDay();
        Assert.Equal([account], await DueAsync(app));
    }

    [Fact]
    public async Task Steam_not_answering_is_kept_and_tried_again_an_hour_later()
    {
        var (steam, clock) = (new FakeSteam { Unreachable = true }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        Assert.Equal(1, await TurnAsync(app));
        Assert.Contains("could not be read (unavailable)", app.Logs.Text, StringComparison.Ordinal);

        // Not at every turn: an hour later.
        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(0, await TurnAsync(app));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await TurnAsync(app));
        // The same trouble, lasting: said once.
        Assert.Equal(1, app.Logs.Count("could not be read (unavailable)"));

        // Asked for by hand meanwhile: the answer is the sync, failed, not an error of the request.
        clock.Advance(TimeSpan.FromMinutes(5));
        var asked = await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        var run = await asked.JsonAsync();
        Assert.Equal(("failed", "unavailable"), (run.GetProperty("outcome").GetString(), run.GetProperty("error").GetString()));

        // Steam is back: the reading of the day is made, an hour after the last scheduled failure.
        steam.Unreachable = false;
        clock.Advance(TimeSpan.FromMinutes(55));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("is read again"));
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await TurnAsync(app));

        await using var scope = app.Services.CreateAsyncScope();
        var runs = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().SyncRuns.AsNoTracking().OrderBy(r => r.StartedAt).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            [("scheduled", "failed", "unavailable"), ("scheduled", "failed", "unavailable"), ("manual", "failed", "unavailable"), ("scheduled", "succeeded", null)],
            runs.Select(r => (r.Trigger, r.Outcome, r.Error)).ToArray());
        Assert.Equal("Steam did not answer", runs[0].Detail);
        Assert.Null(runs[0].SnapshotId);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "refused")]
    [InlineData(HttpStatusCode.NotFound, "unreadable")]
    public async Task A_failure_that_trying_again_would_repeat_waits_for_the_next_day(HttpStatusCode status, string error)
    {
        var (steam, clock) = (new FakeSteam { Status = status }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        Assert.Equal(1, await TurnAsync(app));
        clock.Advance(TimeSpan.FromHours(6));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Single(steam.Requests);

        clock.NextDay();
        Assert.Equal([account], await DueAsync(app));

        await using var scope = app.Services.CreateAsyncScope();
        var run = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().SyncRuns.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(("failed", error), (run.Outcome, run.Error));
    }

    [Fact]
    public async Task Without_a_key_the_sync_fails_and_steam_is_not_asked()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        var nowhere = Path.Combine(Path.GetTempPath(), $"respawn-no-steam-key-{Guid.NewGuid():N}");
        await using var app = await StartAsync(steam, clock, new() { ["RESPAWN_STEAM_API_KEY"] = null, ["RESPAWN_STEAM_API_KEY_FILE"] = nowhere });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        Assert.Equal(1, await TurnAsync(app));
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await TurnAsync(app));
        var asked = await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).JsonAsync();

        Assert.Equal(("failed", "not_configured"), (asked.GetProperty("outcome").GetString(), asked.GetProperty("error").GetString()));
        Assert.Empty(steam.Requests);
    }

    [Fact]
    public async Task A_game_steam_no_longer_lists_is_flagged_and_never_taken_out()
    {
        var (steam, clock) = (new FakeSteam { Body = Library((620, "Portal 2", 90), (400, "Portal", 30)) }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync(app));
        Assert.Null(await MissingSinceAsync(browser, "Portal"));

        // Steam now answers without Portal, in an answer that agrees with itself: refunded, or cut
        // short. Day after day, and asked for by hand: the game stays, flagged since the first.
        steam.Body = Library((620, "Portal 2", 90));
        clock.NextDay();
        var first = clock.Now;
        Assert.Equal(1, await TurnAsync(app));
        for (var day = 0; day < 3; day++)
        {
            clock.NextDay();
            Assert.Equal(1, await TurnAsync(app));
        }

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.OK, await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(["Portal", "Portal 2"], await NamesAsync(browser));
        Assert.Equal(first, await MissingSinceAsync(browser, "Portal"));
        Assert.Null(await MissingSinceAsync(browser, "Portal 2"));

        // Listed again: the flag goes.
        steam.Body = Library((620, "Portal 2", 90), (400, "Portal", 30));
        clock.NextDay();
        Assert.Equal(1, await TurnAsync(app));
        Assert.Null(await MissingSinceAsync(browser, "Portal"));
    }

    [Fact]
    public async Task A_sync_started_goes_on_when_its_request_is_given_up()
    {
        var (steam, clock) = (new FakeSteam { Body = Library((620, "Portal 2", 90)) }, new TestClock());
        // Steam is slow, and the visitor leaves the page while it is asked: the connection is cut,
        // as the server sees it, once Steam has been reached.
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ends = new RequestEnds();
        steam.Before = () =>
        {
            reached.TrySetResult();
            return answers.Task;
        };
        await using var app = await steam.StartAppAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<IStartupFilter>(new CutConnection(reached.Task, cut));
            services.AddSingleton<IStartupFilter>(ends);
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        using var leaving = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/linked-accounts/{account}/sync");
        leaving.Headers.Add(CutConnection.Header, "1");
        var request = browser.SendAsync(leaving, TestContext.Current.CancellationToken);
        // The request's own cancellation fired on the server, and the reading did not stop for it.
        Assert.True(await cut.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        // The reading is still on its way: asking again does not start another.
        Assert.Equal(
            (HttpStatusCode.Conflict, "sync_in_progress"),
            await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());

        // Steam answers at last: the library is recorded and the run kept, with nobody waiting.
        answers.SetResult();
        await ends.Ended;
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var run = await db.SyncRuns.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(("manual", "succeeded"), (run.Trigger, run.Outcome));
        Assert.Equal([("Portal 2", 5400L)], await PlaytimesAsync(browser));

        // And giving up is no way around the pause: Steam was asked once.
        Assert.Equal(
            (HttpStatusCode.TooManyRequests, "too_many_requests"),
            await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Single(steam.Requests);

        // The visitor who left got no answer.
        await Assert.ThrowsAnyAsync<Exception>(() => request);
    }

    [Fact]
    public async Task A_reading_whose_run_cannot_be_kept_leaves_nothing_and_is_not_made_again_at_every_turn()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await steam.StartAppAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddScoped<ISyncRunStore, FailingRuns>();
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // Steam answers, the library is recorded, and the run cannot be written: all of it is undone.
        Assert.Equal(0, await TurnAsync(app));
        Assert.Contains("did not end", app.Logs.Text, StringComparison.Ordinal);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Equal((0, 0, 0), (await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.Ownerships.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.Observations.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));

        // The account is still due, and Steam is not asked again at every turn for that: an hour later.
        Assert.Equal([account], await DueAsync(app));
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, await TurnAsync(app));
        clock.Advance(TimeSpan.FromMinutes(50));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Single(steam.Requests);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(2, steam.Requests.Count);
    }

    [Fact]
    public async Task An_answer_the_catalogue_refuses_is_a_failed_sync_kept_once()
    {
        var (store, clock) = (new OtherStore(), new TestClock());
        await using var app = await TestApp.StartAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<ILibrarySource>(store);
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser, "player-1", source: store.Source);
        // A connector gone wrong: a playtime below zero.
        store.Answer = () => Task.FromResult(new LibraryReading(
            "library", clock.Now, "{}", [new OwnedItem("1", "A game", TimeSpan.FromMinutes(-5), null)], Complete: true));

        Assert.Equal(1, await TurnAsync(app));
        clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(1, store.Asked);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var run = await db.SyncRuns.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((account, "failed", "unreadable", null), (run.LinkedAccountId, run.Outcome, run.Error, run.SnapshotId));
        Assert.StartsWith("the reading could not be recorded", run.Detail, StringComparison.Ordinal);
        Assert.Equal(0, await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_turn_that_throws_the_same_way_again_is_said_once_with_one_line_for_the_others_of_its_look()
    {
        var (steam, clock, runs) = (new FakeSteam(), new TestClock(), new RunsSwitch());
        await using var app = await steam.StartAppAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddScoped<ISyncRunStore>(provider => runs.Failing
                ? new FailingRuns()
                : new EfSyncRunStore(provider.GetRequiredService<GamesDbContext>()));
        });
        using var browser = app.Browser();
        using var other = app.Browser();
        await LinkAsync(app, browser);
        TestDatabase.OpenRegistration();
        await LinkAsync(app, other, "76561190000000002", "second@example.org");
        const string Thrown = "System.InvalidOperationException: the run cannot be written";

        // Both turns throw the same way: what was thrown is said once, and the other turn in one line.
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(2, steam.Requests.Count);
        Assert.Equal((1, 1, 1), (app.Logs.Count("did not end;"), app.Logs.Count(Thrown), app.Logs.Count("1 more turns did not end, for the same reason")));

        // An hour later, the same again: nothing more is said.
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(4, steam.Requests.Count);
        Assert.Equal((1, 1, 1), (app.Logs.Count("did not end;"), app.Logs.Count(Thrown), app.Logs.Count("more turns did not end")));

        // The runs can be kept again: said once for each account.
        runs.Failing = false;
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(2, await TurnAsync(app));
        Assert.Equal(2, app.Logs.Count("is read again"));
    }

    [Fact]
    public async Task The_trouble_of_an_account_unlinked_while_failing_is_forgotten()
    {
        var (steam, clock) = (new FakeSteam { Unreachable = true }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var gone = await LinkAsync(app, browser);
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await LinkAsync(app, other, "76561190000000002", "second@example.org");
        var schedule = Assert.Single(app.Services.GetServices<IHostedService>().OfType<SyncScheduler>());

        Assert.Equal(2, await TurnAsync(app));
        Assert.Equal((2, 2), (schedule.Remembered, app.Logs.Count("could not be read (unavailable)")));

        // One account goes while its store cannot be read; the other still fails, a week later too.
        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{gone}", TestContext.Current.CancellationToken).StatusAsync());
        clock.Advance(DueScheduler<Guid>.ForgetAfter + TimeSpan.FromMinutes(1));
        Assert.Equal(1, await TurnAsync(app));

        // The account gone is forgotten; the other's trouble is still known, and not said again.
        Assert.Equal((1, 2), (schedule.Remembered, app.Logs.Count("could not be read (unavailable)")));
    }

    [Fact]
    public async Task A_commit_whose_answer_is_lost_is_not_made_twice()
    {
        var (steam, clock, lost) = (new FakeSteam(), new TestClock(), new LostCommit());
        await using var app = await steam.StartAppAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.ConfigureDbContext<GamesDbContext>(options => options.AddInterceptors(lost));
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // The reading is committed, and the connection is lost before PostgreSQL says so: the
        // transaction is asked about, not made again.
        lost.Next();
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(0, lost.Left);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            Assert.Equal((1, 1), (await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.SyncRuns.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
        }

        // An unlinking likewise: done, and answered as done, not as an account gone meanwhile.
        lost.Next();
        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(0, lost.Left);
    }

    [Fact]
    public async Task A_commit_still_under_way_when_its_answer_is_lost_is_waited_for_not_made_again()
    {
        var (steam, clock, underWay) = (new FakeSteam(), new TestClock(), new CommitUnderWay(TestDatabase.Url));
        await using var app = await steam.StartAppAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.ConfigureDbContext<GamesDbContext>(options => options.AddInterceptors(underWay));
        });
        using var browser = app.Browser();
        await LinkAsync(app, browser);

        // Asked about at once, the transaction is still in progress: it is waited for, found committed,
        // and the reading is not made a second time once it lands.
        underWay.Next();
        Assert.Equal(1, await TurnAsync(app));
        await underWay.Ended;
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Equal((1, 1), (await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.SyncRuns.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_text_cut_to_its_column_is_cut_on_a_whole_character()
    {
        var (store, clock) = (new OtherStore(), new TestClock());
        await using var app = await TestApp.StartAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<ILibrarySource>(store);
        });
        using var browser = app.Browser();
        await LinkAsync(app, browser, "player-1", source: store.Source);

        // A name whose last character that fits is two UTF-16 units across the column's end: the
        // whole character goes, never half of it, which PostgreSQL would refuse with the reading.
        var name = new string('a', Limits.Name - 1) + "\U0001F3AE and more";
        store.Answer = () => Task.FromResult(new LibraryReading(
            "library", clock.Now, "{}", [new OwnedItem("1", name, TimeSpan.FromMinutes(5), null)], Complete: true));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal([new string('a', Limits.Name - 1)], await NamesAsync(browser));

        // Likewise what a store said when it could not be read: the run is kept, cut short of it.
        var detail = new string('b', Limits.SyncDetail - 1) + "\U0001F3AE and more";
        store.Answer = () => throw new SourceException(SourceError.Unavailable, detail);
        clock.NextDay();
        Assert.Equal(1, await TurnAsync(app));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var failed = await db.SyncRuns.AsNoTracking().SingleAsync(run => run.Outcome == "failed", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new string('b', Limits.SyncDetail - 1), failed.Detail);
    }

    [Fact]
    public async Task An_account_unlinked_while_it_is_read_keeps_nothing()
    {
        var (store, clock) = (new OtherStore(), new TestClock());
        await using var app = await TestApp.StartAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<ILibrarySource>(store);
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser, "player-1", source: store.Source);
        store.Answer = async () =>
        {
            // Its owner unlinks it while the store is answering.
            Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}").StatusAsync());
            return new LibraryReading("library", clock.Now, "{}", [new OwnedItem("1", "A game", TimeSpan.FromMinutes(5), null)], Complete: true);
        };

        Assert.Equal(0, await TurnAsync(app));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Equal(
            (0, 0, 0, 0),
            (await db.SyncRuns.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.Ownerships.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.LinkedAccounts.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
        Assert.DoesNotContain("did not end", app.Logs.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reading_made_late_in_a_day_does_not_hold_back_the_next_days()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        var day = SyncSchedule.DayOf(clock.Now);

        // Steam did not answer all day, and does five minutes before the next day starts.
        steam.Unreachable = true;
        clock.Now = day.AddHours(22).AddMinutes(55);
        Assert.Equal(1, await TurnAsync(app));
        steam.Unreachable = false;
        clock.Now = day.AddHours(23).AddMinutes(55);
        Assert.Equal(1, await TurnAsync(app));

        // The new day's reading is made at its first turn, ten minutes later.
        clock.Now = day.AddDays(1).AddMinutes(5);
        Assert.Equal([account], await DueAsync(app));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(3, steam.Requests.Count);
    }

    [Fact]
    public async Task The_pause_holds_for_a_sync_that_left_no_run()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await steam.StartAppAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddScoped<ISyncRunStore, FailingRuns>();
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // Steam is asked, and the run cannot be written: nothing in the database says a sync ran.
        Assert.Equal(
            (HttpStatusCode.InternalServerError, "internal_error"),
            await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.TooManyRequests, "too_many_requests"),
            await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Single(steam.Requests);

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(
            (HttpStatusCode.InternalServerError, "internal_error"),
            await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(2, steam.Requests.Count);
    }

    [Fact]
    public async Task The_app_stopping_while_a_library_is_read_is_not_an_error()
    {
        var (steam, clock, ends) = (new FakeSteam(), new TestClock(), new RequestEnds());
        await using var app = await steam.StartAppAsync(null, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<IStartupFilter>(ends);
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        steam.Before = () =>
        {
            reached.TrySetResult();
            return Task.Delay(Timeout.Infinite);
        };

        // Taken while the app runs: once stopped, it hands out nothing.
        var gate = app.Services.GetRequiredService<SyncGate>();
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

        var request = browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        lifetime.StopApplication();

        // Whoever was waiting gets no answer, the log no error, and the account is free again: once the
        // server is done with the request, which the visitor's side giving up does not say.
        await Assert.ThrowsAnyAsync<Exception>(() => request);
        await ends.Ended;
        Assert.DoesNotContain("unhandled error", app.Logs.Text, StringComparison.Ordinal);
        Assert.NotNull(gate.TryTake(account));
    }

    [Fact]
    public async Task Unlinking_forgets_the_syncs_too()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync(app));
        steam.Unreachable = true;
        clock.Advance(TimeSpan.FromMinutes(2));
        await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}", TestContext.Current.CancellationToken).StatusAsync());

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Equal((0, 0, 0), (await db.SyncRuns.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.RawSnapshots.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.LinkedAccounts.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
        Assert.Empty(await DueAsync(app));
    }

    [Fact]
    public async Task Unlinking_forgets_what_the_gates_remember_of_the_account()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        var (syncs, reviews, covers) = (
            app.Services.GetRequiredService<SyncGate>(),
            app.Services.GetRequiredService<YearInReviewGate>(),
            app.Services.GetRequiredService<CoverGate>());

        // Tried by each schedule, and two answers of the store that named none of its games.
        var now = clock.GetUtcNow();
        syncs.Tried((account, SyncTrigger.Manual), now);
        syncs.Tried((account, SyncTrigger.Scheduled), now);
        reviews.Tried(account, now);
        covers.Tried(account, now);
        covers.Empty(account);
        covers.Empty(account);

        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}", TestContext.Current.CancellationToken).StatusAsync());

        Assert.Null(syncs.TriedAt((account, SyncTrigger.Manual)));
        Assert.Null(syncs.TriedAt((account, SyncTrigger.Scheduled)));
        Assert.Null(reviews.TriedAt(account));
        Assert.Null(covers.TriedAt(account));
        Assert.Equal(1, covers.Empty(account));
    }

    [Fact]
    public async Task Without_a_database_the_schedule_says_so_once_and_goes_on()
    {
        await using var app = TestApp.Offline();

        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(0, await TurnAsync(app));

        Assert.Equal(1, app.Logs.Count("library sync: nothing can be scheduled for now"));
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/healthz", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task A_look_while_another_caller_connects_to_the_database_is_no_trouble()
    {
        // After a start the schedules all look at the same moment, and one of them connects and migrates
        // while the others wait: here a request connects, held in its migration.
        TestDatabase.EnsureCreated();
        // TestApp.Create empties nothing, and a turn counts the accounts it syncs: none may be left by
        // the class's other tests, whatever order they ran in.
        TestDatabase.Truncate();
        using var migration = new HeldMigration();
        await using var app = TestApp.Create(Debug, services => services.AddSingleton<ISchemaMigrator>(migration));
        using var client = app.CreateClient();
        var connecting = client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken);
        await migration.EnteredAsync();

        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("library sync: skipped a look, the database is being migrated"));
        migration.Release();
        // The request waited a moment, then was told the database is busy; once migrated, the app is ready.
        // It says when to ask again, which the front follows.
        var busy = await connecting;
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "database_unavailable"), await busy.RefusalAsync());
        Assert.Equal(TimeSpan.FromSeconds(2), busy.Headers.RetryAfter?.Delta);
        await app.ReadyAsync(client);
        Assert.Equal(0, await TurnAsync(app));

        Assert.Equal(1, app.Logs.Count("skipped a look"));
        Assert.Equal(0, app.Logs.Count("nothing can be scheduled for now"));
        Assert.Equal(0, app.Logs.Count("the schedule is back"));
    }

    [Fact]
    public async Task A_connection_still_under_way_at_the_next_look_is_said_once()
    {
        TestDatabase.EnsureCreated();
        TestDatabase.Truncate();
        using var migration = new HeldMigration();
        await using var app = TestApp.Create(services: services => services.AddSingleton<ISchemaMigrator>(migration));
        using var client = app.CreateClient();
        var connecting = client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken);
        await migration.EnteredAsync();

        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(0, app.Logs.Count("nothing can be scheduled for now"));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("library sync: nothing can be scheduled for now: the database's schemas are being migrated"));

        migration.Release();
        // The request waited a moment, then was told the database is busy; once migrated, the app is ready.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await connecting).StatusCode);
        await app.ReadyAsync(client);
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("library sync: the schedule is back"));
    }

    [Fact]
    public async Task A_trouble_said_before_a_skipped_look_is_neither_repeated_nor_declared_over()
    {
        TestDatabase.EnsureCreated();
        TestDatabase.Truncate();
        var clock = new TestClock();
        using var migration = new HeldMigration { FailFirst = true };
        await using var app = TestApp.Create(services: services => services
            .AddSingleton<TimeProvider>(clock)
            .AddSingleton<ISchemaMigrator>(migration));
        // The app starts, and with it the first attempt, which fails in its migration.
        _ = app.Services;
        await app.Logs.WaitForAsync("schema migration failed");
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("library sync: nothing can be scheduled for now: the schema migration failed"));

        // The pause after a failed migration is over: a request connects, held in its migration.
        clock.Advance(TimeSpan.FromMinutes(2));
        using var client = app.CreateClient();
        var connecting = client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken);
        await migration.EnteredAsync();
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("nothing can be scheduled for now"));
        Assert.Equal(0, app.Logs.Count("the schedule is back"));

        migration.Release();
        // The request waited a moment, then was told the database is busy; once migrated, the app is ready.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await connecting).StatusCode);
        await app.ReadyAsync(client);
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("nothing can be scheduled for now"));
        Assert.Equal(1, app.Logs.Count("library sync: the schedule is back"));
    }

    [Fact]
    public async Task The_description_says_what_a_sync_answers()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();

        var api = await ApiDescription.ReadAsync(browser);

        Assert.Equal(["200", "401", "403", "404", "409", "429"], api.Statuses("/api/v1/linked-accounts/{id}/sync", "post"));
        Assert.Equal(
            ["error", "finished_at", "id", "linked_account_id", "outcome", "own_key", "started_at", "trigger"],
            api.Fields("SyncRunResponse").Order(StringComparer.Ordinal));

        // Where each linked account's sync stands, with the list of them.
        Assert.Contains("sync", api.Fields("LinkedAccountResponse"));
        Assert.Equal(["last", "last_succeeded_at", "running"], api.Fields("SyncStateResponse").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_linked_account_says_where_its_sync_stands()
    {
        var (steam, clock) = (new FakeSteam { Body = Library((620, "Portal 2", 90)) }, new TestClock());
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        // Never read.
        Assert.Equal((false, null, null, null, null), await SyncStateAsync(browser));

        // Being read: the schedule's reading is seen while Steam has not answered.
        var (reached, release) = (new TaskCompletionSource(), new TaskCompletionSource());
        steam.Before = () =>
        {
            reached.TrySetResult();
            return release.Task;
        };
        var turn = TurnAsync(app);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal((true, null, null, null, null), await SyncStateAsync(browser));
        release.SetResult();
        Assert.Equal(1, await turn);
        steam.Before = null;

        // Read: the run, and how fresh the library is.
        var read = clock.Now;
        Assert.Equal((false, "scheduled", "succeeded", null, read), await SyncStateAsync(browser));

        // Steam away: the last run says why, and the library is as fresh as it was.
        steam.Unreachable = true;
        clock.Advance(TimeSpan.FromMinutes(2));
        await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);
        Assert.Equal((false, "manual", "failed", "unavailable", read), await SyncStateAsync(browser));

        // Nothing visible is not a success either.
        steam.Unreachable = false;
        steam.Body = Library();
        clock.Advance(TimeSpan.FromMinutes(2));
        await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);
        Assert.Equal((false, "manual", "nothing_visible", null, read), await SyncStateAsync(browser));

        // Read again.
        steam.Body = Library((620, "Portal 2", 150));
        clock.Advance(TimeSpan.FromMinutes(2));
        await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken);
        Assert.Equal((false, "manual", "succeeded", null, clock.Now), await SyncStateAsync(browser));
    }

    private static async Task<(bool Running, string? Trigger, string? Outcome, string? Error, DateTimeOffset? LastSucceededAt)> SyncStateAsync(HttpClient browser)
    {
        var account = Assert.Single((await browser.GetAsync("/api/v1/linked-accounts").JsonAsync()).GetProperty("accounts").EnumerateArray());
        var sync = account.GetProperty("sync");
        string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();
        var last = sync.GetProperty("last");
        return (
            sync.GetProperty("running").GetBoolean(),
            last.ValueKind == JsonValueKind.Null ? null : Text(last, "trigger"),
            last.ValueKind == JsonValueKind.Null ? null : Text(last, "outcome"),
            last.ValueKind == JsonValueKind.Null ? null : Text(last, "error"),
            sync.GetProperty("last_succeeded_at") is { ValueKind: JsonValueKind.String } at ? at.GetDateTimeOffset() : null);
    }

    private static Task<TestApp> StartAsync(FakeSteam steam, TestClock clock, Dictionary<string, string?>? settings = null) =>
        steam.StartAppAsync(settings, services => services.AddSingleton<TimeProvider>(clock));

    /// <summary>Steam's answer for a library, in Steam's shape: an app id, a name, minutes played.</summary>
    private static string Library(params (int AppId, string Name, int Minutes)[] games) =>
        JsonSerializer.Serialize(new
        {
            response = new
            {
                game_count = games.Length,
                games = games.Select(game => new { appid = game.AppId, name = game.Name, playtime_forever = game.Minutes }),
            },
        });

    /// <summary>Settings that let the schedules' debug lines reach the log.</summary>
    private static Dictionary<string, string?> Debug => new() { ["Logging:LogLevel:Respawn.Games.Api"] = "Debug" };

    /// <summary>One turn of the schedule, as the app's timer runs it. Returns how many syncs ended.</summary>
    private static Task<int> TurnAsync(TestApp app) =>
        TurnAsync<SyncScheduler>(app);

    private static async Task<IReadOnlyList<Guid>> DueAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISyncService>().GetDueAsync(default);
    }

    private static async Task<JsonElement[]> LibraryAsync(HttpClient browser) =>
        [.. (await browser.GetAsync("/api/v1/library").JsonAsync()).GetProperty("games").EnumerateArray()];

    private static async Task<string[]> NamesAsync(HttpClient browser) =>
        [.. (await LibraryAsync(browser)).Select(game => game.GetProperty("name").GetString()!)];

    private static async Task<(string Name, long Seconds)[]> PlaytimesAsync(HttpClient browser) =>
        [.. (await LibraryAsync(browser)).Select(game => (game.GetProperty("name").GetString()!, game.GetProperty("playtime_seconds").GetInt64()))];

    /// <summary>Since when a game's entry is flagged as missing; null when it is not.</summary>
    private static async Task<DateTimeOffset?> MissingSinceAsync(HttpClient browser, string name)
    {
        var game = Assert.Single(await LibraryAsync(browser), game => game.GetProperty("name").GetString() == name);
        return game.GetProperty("entries")[0].GetProperty("missing_since") is { ValueKind: JsonValueKind.String } since
            ? since.GetDateTimeOffset()
            : null;
    }

    /// <summary>Cuts the connection of a request that carries its header, once a moment has come:
    /// what the server sees when a visitor leaves. It says whether the request's own cancellation
    /// fired, and lets the rest of the pipeline go on.</summary>
    private sealed class CutConnection(Task when, TaskCompletionSource<bool> cut) : IStartupFilter
    {
        public const string Header = "X-Test-Cut-Connection";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => builder =>
        {
            builder.Use(async (context, following) =>
            {
                if (!context.Request.Headers.ContainsKey(Header))
                {
                    await following(context);
                    return;
                }

                var rest = following(context);
                await when;
                context.Abort();
                cut.TrySetResult(context.RequestAborted.IsCancellationRequested);
                await rest;
            });
            next(builder);
        };
    }

    /// <summary>Says when the server is done with the first sync asked, error handling and all: what the
    /// visitor's side cannot tell once it gave up or was cut off.</summary>
    private sealed class RequestEnds : IStartupFilter
    {
        private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _started;

        public Task Ended => _ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => builder =>
        {
            builder.Use(async (context, following) =>
            {
                var first = context.Request.Path.Value?.EndsWith("/sync", StringComparison.Ordinal) == true
                    && Interlocked.Exchange(ref _started, 1) == 0;
                try
                {
                    await following(context);
                }
                finally
                {
                    if (first)
                    {
                        _ended.TrySetResult();
                    }
                }
            });
            next(builder);
        };
    }

    /// <summary>Loses the connection once a transaction is committed, before the app hears of it, as a
    /// network that drops at that moment would: the next commit once <see cref="Next"/> is called.</summary>
    private sealed class LostCommit : DbTransactionInterceptor
    {
        private int _left;

        /// <summary>How many commits are still to be lost.</summary>
        public int Left => Volatile.Read(ref _left);

        public void Next() => Interlocked.Exchange(ref _left, 1);

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken) =>
            Interlocked.CompareExchange(ref _left, 0, 1) == 1
                ? throw new NpgsqlException("the connection was lost at the commit", new IOException("connection reset"))
                : Task.CompletedTask;
    }

    /// <summary>A commit whose answer is lost while the server is still making it, once <see cref="Next"/>
    /// is called: the unit of work is told the id of another transaction, which holds the catalogue's
    /// lock and ends, committed, once the app asks about the lost answer and waits for it, as the
    /// commit under way would.</summary>
    private sealed class CommitUnderWay(string url) : DbCommandInterceptor, IDbTransactionInterceptor
    {
        /// <summary>Takes the catalogue's advisory lock (7306) as the unit of work does, and says the id
        /// of the transaction that holds it.</summary>
        private const string Take = "SELECT pg_current_xact_id()::text::bigint FROM pg_advisory_xact_lock(7306)";

        /// <summary>The app has asked about the commit it lost.</summary>
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _armed;

        private int _lose;

        private NpgsqlConnection? _other;

        private NpgsqlTransaction? _underWay;

        /// <summary>The other transaction's end, once the answer was lost.</summary>
        public Task Ended { get; private set; } = Task.CompletedTask;

        public void Next() => Interlocked.Exchange(ref _armed, 1);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("pg_current_xact_id", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref _armed, 0, 1) == 1)
            {
                _other = TestDatabase.Open(url);
                _underWay = await _other.BeginTransactionAsync(cancellationToken);
                await using var take = new NpgsqlCommand(Take, _other, _underWay);
                var id = (long)(await take.ExecuteScalarAsync(cancellationToken))!;
                command.CommandText = "SELECT @id AS \"Value\"";
                command.Parameters.Clear();
                command.Parameters.Add(new NpgsqlParameter<long>("id", id));
                Interlocked.Exchange(ref _lose, 1);
            }
            else if (command.CommandText.Contains("pg_xact_status", StringComparison.Ordinal) && _underWay is not null)
            {
                _asked.TrySetResult();
            }

            return result;
        }

        public Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref _lose, 0, 1) != 1)
            {
                return Task.CompletedTask;
            }

            Ended = EndAsync();
            throw new NpgsqlException("the connection was lost at the commit", new IOException("connection reset"));
        }

        /// <summary>Commits once the app's question about the lost commit waits behind this transaction:
        /// the commit is still under way when it is asked about, whatever the pace of the machine.</summary>
        private async Task EndAsync()
        {
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await _asked.Task.WaitAsync(deadline.Token);

                // Watched from a connection of its own, out of any transaction: each look is a new
                // snapshot of the server's activity, and the question is told from any other statement
                // that waits behind this transaction meanwhile.
                await using var watch = TestDatabase.Open(url);
                await using var waiting = new NpgsqlCommand(
                    "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE query LIKE '%pg_xact_status(%' AND @holder = ANY (pg_blocking_pids(pid)))", watch);
                waiting.Parameters.Add(new NpgsqlParameter<int>("holder", _other!.ProcessID));
                while (!(bool)(await waiting.ExecuteScalarAsync(deadline.Token))!)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);
                }
            }
            finally
            {
                await _underWay!.CommitAsync();
                await _underWay.DisposeAsync();
                await _other!.DisposeAsync();
            }
        }
    }

    /// <summary>Whether the runs cannot be written, for the scopes made after it changed.</summary>
    private sealed class RunsSwitch
    {
        public volatile bool Failing = true;
    }

    /// <summary>The runs cannot be written, and none was ever kept.</summary>
    private sealed class FailingRuns : ISyncRunStore
    {
        public Task AddAsync(SyncRun run, CancellationToken ct) => throw new InvalidOperationException("the run cannot be written");

        public Task<IReadOnlyList<SyncRun>> ListSinceAsync(DateTimeOffset since, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SyncRun>>([]);

        public Task<SyncRun?> FindLatestAsync(Guid linkedAccountId, CancellationToken ct) => Task.FromResult<SyncRun?>(null);

        public Task<IReadOnlyDictionary<Guid, LatestRuns>> FindLatestAsync(IReadOnlyCollection<Guid> linkedAccountIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Guid, LatestRuns>>(linkedAccountIds.ToDictionary(id => id, _ => new LatestRuns(null, null)));
    }

    /// <summary>A last migration that waits for the test, so that the connection stays under way. It
    /// fails if the test never lets it go, and lets it go when disposed, so that a failed test does not
    /// leave a thread waiting.</summary>
    private sealed class HeldMigration : ISchemaMigrator, IDisposable
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        /// <summary>Whether the first migration fails at once instead of being held.</summary>
        public bool FailFirst { get; init; }

        public async Task MigrateAsync(DbDataSource dataSource, CancellationToken ct)
        {
            if (FailFirst && Interlocked.Increment(ref _calls) == 1)
            {
                throw new InvalidOperationException("the test fails the first migration");
            }

            _entered.TrySetResult();
            await _released.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        }

        public Task EnteredAsync() => _entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void Release() => _released.TrySetResult();

        public void Dispose() => Release();
    }

    /// <summary>A connector to a store that is not Steam, answering what a test makes it say.</summary>
    private sealed class OtherStore : ILibrarySource
    {
        public string Source => "other";

        public TimeSpan RecentWindow => TimeSpan.FromDays(14);

        public Func<Task<LibraryReading>> Answer { get; set; } = () => throw new InvalidOperationException("no answer was set");

        public int Asked { get; private set; }

        public Task<LibraryReading> ReadLibraryAsync(string externalId, string? credential, CancellationToken ct)
        {
            Asked++;
            return Answer();
        }

        public bool IsCredential(string credential) => false;
    }
}
