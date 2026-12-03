using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>The games that may be finished: played as long as IGDB says a game takes at a normal pace, until
/// the account says they are finished, endless, or not finished; a game answered "not finished" comes back
/// once played half as long again.</summary>
public sealed class MaybeFinishedTests
{
    /// <summary>Portal 2's time in the recorded library: 1,843 minutes, past IGDB's normal 34,200 seconds.
    /// Half-Life 2's 734 minutes fall short of its 50,400; Portal was never launched.</summary>
    private const long Portal2Seconds = 1843 * 60;

    [Fact]
    public async Task A_game_played_as_long_as_it_takes_is_offered_until_answered_not_finished()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser);
        var portal2 = games["Portal 2"];

        var offered = Assert.Single(await OfferedAsync(browser));
        Assert.Equal(portal2, offered.GetProperty("game_id").GetGuid());
        Assert.Equal(34200, offered.GetProperty("normally_seconds").GetInt32());
        Assert.Equal(["Shooter", "Puzzle", "Adventure"], Words(offered.GetProperty("genres")));

        // Not finished: kept with the time played so far, and the game is no longer offered.
        var answered = await browser.PutAsync($"/api/v1/games/{portal2}/not-finished", null, TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(Portal2Seconds, NotFinished(answered));
        Assert.Equal(Portal2Seconds, NotFinished(await browser.GetAsync($"/api/v1/games/{portal2}", TestContext.Current.CancellationToken).JsonAsync()));
        Assert.Equal(Portal2Seconds, NotFinished(await LibraryGameAsync(browser, portal2)));
        Assert.Empty(await OfferedAsync(browser));

        // Another account that owns the game too has answered nothing: it is still offered it.
        using var other = await OtherAccountAsync(app, withSameLibrary: true);
        Assert.Equal(portal2, Assert.Single(await OfferedAsync(other)).GetProperty("game_id").GetGuid());
        Assert.Null(NotFinished(await LibraryGameAsync(other, portal2)));

        // Offered again once played half as long again, not a second before.
        await SetPlaytimeAsync(app, portal2, Portal2Seconds * 3 / 2 - 60);
        Assert.Empty(await OfferedAsync(browser));
        await SetPlaytimeAsync(app, portal2, Portal2Seconds * 3 / 2);
        Assert.Single(await OfferedAsync(browser));

        // Answered again, the time of now is counted from.
        Assert.Equal(Portal2Seconds * 3 / 2, NotFinished(await browser.PutAsync($"/api/v1/games/{portal2}/not-finished", null, TestContext.Current.CancellationToken).JsonAsync()));
        Assert.Empty(await OfferedAsync(browser));

        // Time lost since the answer (an account unlinked): the answer no longer holds back the game.
        await SetPlaytimeAsync(app, portal2, Portal2Seconds * 3 / 2 - 1);
        Assert.Single(await OfferedAsync(browser));
        Assert.Equal(Portal2Seconds * 3 / 2 - 1, NotFinished(await browser.PutAsync($"/api/v1/games/{portal2}/not-finished", null, TestContext.Current.CancellationToken).JsonAsync()));
        Assert.Empty(await OfferedAsync(browser));

        // Taken back, twice: the game is offered again.
        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Null(NotFinished(await browser.DeleteAsync($"/api/v1/games/{portal2}/not-finished", TestContext.Current.CancellationToken).JsonAsync()));
        }

        Assert.Single(await OfferedAsync(browser));
        Assert.Null(NotFinished(await LibraryGameAsync(browser, portal2)));
    }

    [Fact]
    public async Task An_earlier_answer_not_finished_is_put_back_as_it_was()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser);
        var portal2 = games["Portal 2"];
        var earlier = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

        // An answer given at a third of the time: put back, the game is offered, its time being well past.
        var back = await browser.PutAsJsonAsync(
            $"/api/v1/games/{portal2}/not-finished", new { playtime_seconds = Portal2Seconds / 3, at = earlier }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(Portal2Seconds / 3, NotFinished(back));
        Assert.Equal(earlier, back.GetProperty("not_finished").GetProperty("at").GetDateTimeOffset());
        Assert.Single(await OfferedAsync(browser));

        // One given at the time it has: put back, it holds the game back.
        await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/not-finished", new { playtime_seconds = Portal2Seconds, at = earlier }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(await OfferedAsync(browser));

        // A date with an offset is kept as the same moment.
        var shifted = await browser.PutAsJsonAsync(
            $"/api/v1/games/{portal2}/not-finished",
            new { playtime_seconds = 60, at = new DateTimeOffset(2026, 11, 1, 11, 0, 0, TimeSpan.FromHours(1)) }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(earlier, shifted.GetProperty("not_finished").GetProperty("at").GetDateTimeOffset());

        // A time longer than the game was played is kept as the time played.
        var longer = await browser.PutAsJsonAsync(
            $"/api/v1/games/{portal2}/not-finished", new { playtime_seconds = Portal2Seconds * 2, at = earlier }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(Portal2Seconds, NotFinished(longer));

        // A date to come is taken as now; no time, or no date, a time over a century, a date before 1970, is
        // refused.
        var later = await browser.PutAsJsonAsync(
            $"/api/v1/games/{portal2}/not-finished", new { playtime_seconds = 60, at = DateTimeOffset.UtcNow.AddDays(3) }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.True(later.GetProperty("not_finished").GetProperty("at").GetDateTimeOffset() <= DateTimeOffset.UtcNow);
        foreach (var body in new object[]
        {
            new { at = earlier }, new { playtime_seconds = 0, at = earlier }, new { playtime_seconds = 60 },
            new { playtime_seconds = long.MaxValue, at = earlier },
            new { playtime_seconds = 60, at = new DateTimeOffset(1969, 12, 31, 0, 0, 0, TimeSpan.Zero) },
        })
        {
            Assert.Equal(
                HttpStatusCode.UnprocessableEntity,
                await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/not-finished", body, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
        }

        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.PutAsJsonAsync($"/api/v1/games/{Guid.CreateVersion7()}/not-finished", new { playtime_seconds = 60, at = earlier }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());

        // As for an answer of now: a game never played, or not in the library, keeps nothing.
        Assert.Equal(
            (HttpStatusCode.Conflict, "not_played"),
            await browser.PutAsJsonAsync($"/api/v1/games/{games["Portal"]}/not-finished", new { playtime_seconds = 60, at = earlier }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org");
        Assert.Equal(
            (HttpStatusCode.NotFound, "not_in_library"),
            await other.PutAsJsonAsync($"/api/v1/games/{portal2}/not-finished", new { playtime_seconds = 60, at = earlier }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Null(NotFinished(await other.GetAsync($"/api/v1/games/{portal2}", TestContext.Current.CancellationToken).JsonAsync()));
    }

    [Fact]
    public async Task Finished_dropped_or_endless_takes_a_game_off_and_any_other_status_leaves_it()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];

        foreach (var status in new[] { "finished", "dropped" })
        {
            await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status }, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Empty(await OfferedAsync(browser));
        }

        foreach (var status in new[] { "to_play", "playing", "paused" })
        {
            await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status }, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Single(await OfferedAsync(browser));
        }

        await browser.PutAsync($"/api/v1/games/{portal2}/endless", null, TestContext.Current.CancellationToken);
        Assert.Empty(await OfferedAsync(browser));
        await browser.DeleteAsync($"/api/v1/games/{portal2}/endless", TestContext.Current.CancellationToken);
        Assert.Single(await OfferedAsync(browser));
    }

    [Fact]
    public async Task Only_a_game_of_the_library_is_answered_not_finished()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser);
        var portal2 = games["Portal 2"];
        var unknown = Guid.CreateVersion7();

        // A game never played has no time to keep: nothing is kept.
        Assert.Equal((HttpStatusCode.Conflict, "not_played"), await browser.PutAsync($"/api/v1/games/{games["Portal"]}/not-finished", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Null(NotFinished(await browser.GetAsync($"/api/v1/games/{games["Portal"]}", TestContext.Current.CancellationToken).JsonAsync()));

        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.PutAsync($"/api/v1/games/{unknown}/not-finished", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.DeleteAsync($"/api/v1/games/{unknown}/not-finished", TestContext.Current.CancellationToken).RefusalAsync());

        // An account that does not own the game has no time of it to keep; it takes back nothing, not
        // the owner's answer.
        Assert.Equal(Portal2Seconds, NotFinished(await browser.PutAsync($"/api/v1/games/{portal2}/not-finished", null, TestContext.Current.CancellationToken).JsonAsync()));
        using var other = await OtherAccountAsync(app, withSameLibrary: false);
        Assert.Equal((HttpStatusCode.NotFound, "not_in_library"), await other.PutAsync($"/api/v1/games/{portal2}/not-finished", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Null(NotFinished(await other.DeleteAsync($"/api/v1/games/{portal2}/not-finished", TestContext.Current.CancellationToken).JsonAsync()));
        Assert.Equal(Portal2Seconds, NotFinished(await browser.GetAsync($"/api/v1/games/{portal2}", TestContext.Current.CancellationToken).JsonAsync()));

        using var stranger = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.GetAsync("/api/v1/library/maybe-finished", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.PutAsync($"/api/v1/games/{portal2}/not-finished", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{portal2}/not-finished", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task The_routes_are_described()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var api = await ApiDescription.ReadAsync(browser);
        Assert.Equal(["200", "401"], api.Statuses("/api/v1/library/maybe-finished"));
        Assert.Equal(["200", "401", "403", "404", "409", "422"], api.Statuses("/api/v1/games/{id}/not-finished", "put"));
        Assert.Equal(["200", "401", "403", "404"], api.Statuses("/api/v1/games/{id}/not-finished", "delete"));

        Assert.Equal(["games"], api.Fields("MaybeFinishedResponse"));
        Assert.Equal(["playtime_seconds", "at"], api.Fields("NotFinishedResponse"));
        Assert.Equal(["playtime_seconds", "at"], api.Fields("NotFinishedRequest"));
    }

    private static Task<TestApp> StartAsync() => new FakeSteam().StartAppAsync(FakeIgdb.Settings(), new FakeIgdb().Reach);

    private static async Task<List<JsonElement>> OfferedAsync(HttpClient browser) =>
        [.. (await browser.GetAsync("/api/v1/library/maybe-finished").JsonAsync()).GetProperty("games").EnumerateArray()];

    /// <summary>The time kept with the answer "not finished"; null while there is none.</summary>
    private static long? NotFinished(JsonElement answer) =>
        answer.GetProperty("not_finished") is { ValueKind: JsonValueKind.Object } said ? said.GetProperty("playtime_seconds").GetInt64() : null;

    private static async Task<JsonElement> LibraryGameAsync(HttpClient browser, Guid game) =>
        (await browser.GetAsync("/api/v1/library?limit=500").JsonAsync()).GetProperty("games").EnumerateArray()
            .Single(item => item.GetProperty("game_id").GetGuid() == game);

    /// <summary>The game's time, as if a reading had said it.</summary>
    private static async Task SetPlaytimeAsync(TestApp app, Guid game, long seconds)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        await db.Ownerships
            .Where(o => db.StoreEntries.Any(e => e.Id == o.StoreEntryId && e.GameId == game))
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.PlaytimeSeconds, seconds));
    }

    private static string[] Words(JsonElement words) => [.. words.EnumerateArray().Select(word => word.GetString() ?? "")];

    /// <summary>A Steam account linked, its library synced and IGDB asked about its games. Returns the games
    /// by name.</summary>
    private static async Task<Dictionary<string, Guid>> ReadAsync(TestApp app, HttpClient browser)
    {
        await LinkAsync(app, browser);
        await TurnAsync<SyncScheduler>(app);
        await TurnAsync<GameDataScheduler>(app);
        return (await browser.GetAsync("/api/v1/library?limit=500").JsonAsync()).GetProperty("games").EnumerateArray()
            .ToDictionary(game => game.GetProperty("name").GetString() ?? "", game => game.GetProperty("game_id").GetGuid());
    }
}
