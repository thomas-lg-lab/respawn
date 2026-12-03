using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>What an account says of a game: a status set by hand, that the game has no end, and that it is a
/// favourite. Its own,
/// on the game's page and in its library, every other account seeing nothing of it. While it set no
/// status, the game's sessions give one: playing, then paused 30 days after the last.</summary>
public sealed class StatusTests
{
    [Fact]
    public async Task An_account_sets_a_status_by_hand_for_itself_alone_and_takes_it_away()
    {
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(clock);
        using var browser = app.Browser();
        // Portal, never launched: no session gives it a status.
        var portal = (await ReadAsync(app, browser))["Portal"];

        // Nothing said yet.
        Assert.Equal((null, null, null), Status(await GameAsync(browser, portal)));
        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(browser, portal)).GetProperty("status").ValueKind);

        var set = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("finished", "hand"), (Status(set).Value, Status(set).SetBy));
        Assert.Equal(JsonValueKind.Null, set.GetProperty("endless_since").ValueKind);
        Assert.Equal(Status(set), Status(await GameAsync(browser, portal)));
        Assert.Equal(Status(set), Status(await LibraryGameAsync(browser, portal)));

        // The same status again is no change: it keeps its date. Another one is set from now.
        Assert.Equal(Now, Status(set).Since);
        clock.Advance(TimeSpan.FromHours(1));
        var again = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(Status(set), Status(again));
        clock.Advance(TimeSpan.FromHours(1));
        var dropped = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "dropped" }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("dropped", "hand", clock.Now), Status(dropped));

        // Another account that owns the same game sees none.
        using var other = await OtherAccountAsync(app, withSameLibrary: true);
        Assert.Equal((null, null, null), Status(await GameAsync(other, portal)));
        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(other, portal)).GetProperty("status").ValueKind);

        // Taken away, twice: the second changes nothing.
        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal((null, null, null), Status(await browser.DeleteAsync($"/api/v1/games/{portal}/status", TestContext.Current.CancellationToken).JsonAsync()));
        }

        Assert.Equal((null, null, null), Status(await GameAsync(browser, portal)));
        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(browser, portal)).GetProperty("status").ValueKind);
    }

    [Fact]
    public async Task A_status_is_put_back_with_the_date_an_earlier_read_gave()
    {
        await using var app = await StartAsync(new TestClock { Now = Now });
        using var browser = app.Browser();
        var portal = (await ReadAsync(app, browser))["Portal"];
        var earlier = Now.AddDays(-3);

        var back = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "to_play", since = earlier }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("to_play", "hand", earlier), Status(back));
        Assert.Equal(("to_play", "hand", earlier), Status(await GameAsync(browser, portal)));

        // A date with an offset is kept as the same moment.
        var shifted = await browser.PutAsJsonAsync(
            $"/api/v1/games/{portal}/status", new { status = "playing", since = earlier.ToOffset(TimeSpan.FromHours(-5)) }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("playing", "hand", earlier), Status(shifted));

        // A date to come is taken as now; one before 1970 is refused.
        var later = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "paused", since = Now.AddDays(3) }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("paused", "hand", Now), Status(later));
        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            await browser.PutAsJsonAsync(
                $"/api/v1/games/{portal}/status", new { status = "dropped", since = DateTimeOffset.UnixEpoch.AddSeconds(-1) }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task The_sessions_say_playing_then_paused_while_no_status_is_set_by_hand()
    {
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(clock);
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser);
        var (portal2, halfLife2, portal) = (games["Portal 2"], games["Half-Life 2"], games["Portal"]);

        // Portal 2's last session is ten days old, Half-Life 2's from 2012, Portal was never launched.
        var portal2Last = DateTimeOffset.FromUnixTimeSeconds(1793478600);
        var halfLife2Last = DateTimeOffset.FromUnixTimeSeconds(1352742600);
        Assert.Equal(("playing", "play", portal2Last), Status(await GameAsync(browser, portal2)));
        Assert.Equal(("playing", "play", portal2Last), Status(await LibraryGameAsync(browser, portal2)));
        Assert.Equal(("paused", "play", halfLife2Last.AddDays(30)), Status(await GameAsync(browser, halfLife2)));
        Assert.Equal(("paused", "play", halfLife2Last.AddDays(30)), Status(await LibraryGameAsync(browser, halfLife2)));
        Assert.Equal((null, null, null), Status(await LibraryGameAsync(browser, portal)));

        // Thirty days after its last session, a game is paused from that day on.
        clock.Now = portal2Last.AddDays(30).AddSeconds(-1);
        Assert.Equal("playing", Status(await GameAsync(browser, portal2)).Value);
        clock.Now = portal2Last.AddDays(30);
        Assert.Equal(("paused", "play", portal2Last.AddDays(30)), Status(await GameAsync(browser, portal2)));
        Assert.Equal(("paused", "play", portal2Last.AddDays(30)), Status(await LibraryGameAsync(browser, portal2)));

        // A status set by hand wins over the sessions; taken away, the sessions' comes straight back.
        var finished = await browser.PutAsJsonAsync($"/api/v1/games/{halfLife2}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("finished", "hand"), (Status(finished).Value, Status(finished).SetBy));
        Assert.Equal("finished", Status(await LibraryGameAsync(browser, halfLife2)).Value);
        Assert.Equal(
            ("paused", "play", halfLife2Last.AddDays(30)),
            Status(await browser.DeleteAsync($"/api/v1/games/{halfLife2}/status", TestContext.Current.CancellationToken).JsonAsync()));

        // The no-end mark leaves the sessions' status as it is.
        Assert.Equal(
            ("paused", "play", halfLife2Last.AddDays(30)),
            Status(await browser.PutAsync($"/api/v1/games/{halfLife2}/endless", null, TestContext.Current.CancellationToken).JsonAsync()));

        // An account that does not own the game has no session of it, so no status from play.
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org");
        Assert.Equal((null, null, null), Status(await GameAsync(other, portal2)));
    }

    [Fact]
    public async Task Every_status_is_set_and_only_those()
    {
        await using var app = await StartAsync(new TestClock { Now = Now });
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];

        foreach (var status in new[] { "to_play", "playing", "paused", "finished", "dropped" })
        {
            var set = await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
            Assert.Equal(status, Status(set).Value);
        }

        foreach (var body in new object[] { new { status = "done" }, new { status = "Finished" }, new { } })
        {
            Assert.Equal(
                HttpStatusCode.UnprocessableEntity,
                await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", body, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
        }

        Assert.Equal("dropped", Status(await GameAsync(browser, portal2)).Value);
    }

    [Fact]
    public async Task A_game_has_no_end_apart_from_its_status()
    {
        await using var app = await StartAsync(new TestClock { Now = Now });
        using var browser = app.Browser();
        // Portal, never launched: no session gives it a status.
        var portal = (await ReadAsync(app, browser))["Portal"];

        var marked = await browser.PutAsync($"/api/v1/games/{portal}/endless", null, TestContext.Current.CancellationToken).JsonAsync();
        var since = marked.GetProperty("endless_since").GetDateTimeOffset();
        Assert.Equal((null, null, null), Status(marked));

        // Said again, it keeps its date; a status set meanwhile leaves it as it is.
        Assert.Equal(since, (await browser.PutAsync($"/api/v1/games/{portal}/endless", null, TestContext.Current.CancellationToken).JsonAsync()).GetProperty("endless_since").GetDateTimeOffset());
        var playing = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "playing" }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(since, playing.GetProperty("endless_since").GetDateTimeOffset());
        Assert.Equal(since, (await GameAsync(browser, portal)).GetProperty("endless_since").GetDateTimeOffset());
        Assert.Equal(since, (await LibraryGameAsync(browser, portal)).GetProperty("endless_since").GetDateTimeOffset());

        // Taken back, twice; the status stays.
        foreach (var _ in new[] { 1, 2 })
        {
            var back = await browser.DeleteAsync($"/api/v1/games/{portal}/endless", TestContext.Current.CancellationToken).JsonAsync();
            Assert.Equal(JsonValueKind.Null, back.GetProperty("endless_since").ValueKind);
            Assert.Equal("playing", Status(back).Value);
        }

        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(browser, portal)).GetProperty("endless_since").ValueKind);
    }

    [Fact]
    public async Task A_game_is_a_favourite_whatever_its_status()
    {
        await using var app = await StartAsync(new TestClock { Now = Now });
        using var browser = app.Browser();
        // Portal, never launched: no session gives it a status.
        var portal = (await ReadAsync(app, browser))["Portal"];
        Assert.Equal(JsonValueKind.Null, (await GameAsync(browser, portal)).GetProperty("favourite_since").ValueKind);

        var loved = await browser.PutAsync($"/api/v1/games/{portal}/favourite", null, TestContext.Current.CancellationToken).JsonAsync();
        var since = loved.GetProperty("favourite_since").GetDateTimeOffset();
        Assert.Equal(Now, since);
        Assert.Equal((null, null, null), Status(loved));

        // Said again, it keeps its date; a status and an endless mark set meanwhile leave it as it is.
        Assert.Equal(since, (await browser.PutAsync($"/api/v1/games/{portal}/favourite", null, TestContext.Current.CancellationToken).JsonAsync()).GetProperty("favourite_since").GetDateTimeOffset());
        await browser.PutAsync($"/api/v1/games/{portal}/endless", null, TestContext.Current.CancellationToken);
        var dropped = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "dropped" }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(since, dropped.GetProperty("favourite_since").GetDateTimeOffset());
        Assert.Equal(since, (await GameAsync(browser, portal)).GetProperty("favourite_since").GetDateTimeOffset());
        Assert.Equal(since, (await LibraryGameAsync(browser, portal)).GetProperty("favourite_since").GetDateTimeOffset());

        // Taken back, twice; the status and the mark stay.
        foreach (var _ in new[] { 1, 2 })
        {
            var back = await browser.DeleteAsync($"/api/v1/games/{portal}/favourite", TestContext.Current.CancellationToken).JsonAsync();
            Assert.Equal(JsonValueKind.Null, back.GetProperty("favourite_since").ValueKind);
            Assert.Equal("dropped", Status(back).Value);
            Assert.Equal(JsonValueKind.String, back.GetProperty("endless_since").ValueKind);
        }

        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(browser, portal)).GetProperty("favourite_since").ValueKind);

        // Put back as an earlier read gave it, with its date; a date to come is now, one before 1970 refused.
        var earlier = Now.AddDays(-40);
        var putBack = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/favourite", new { since = earlier }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(earlier, putBack.GetProperty("favourite_since").GetDateTimeOffset());
        await browser.DeleteAsync($"/api/v1/games/{portal}/favourite", TestContext.Current.CancellationToken);
        var later = await browser.PutAsJsonAsync($"/api/v1/games/{portal}/favourite", new { since = Now.AddDays(3) }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(Now, later.GetProperty("favourite_since").GetDateTimeOffset());
        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            await browser.PutAsJsonAsync($"/api/v1/games/{portal}/favourite", new { since = new DateTimeOffset(1969, 12, 31, 0, 0, 0, TimeSpan.Zero) }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task A_game_out_of_the_library_has_a_status_too()
    {
        await using var app = await StartAsync(new TestClock { Now = Now });
        using var browser = app.Browser();
        // Portal, never launched: no session gives it a status.
        var portal = (await ReadAsync(app, browser))["Portal"];

        // Another account, which owns nothing: any game of the catalogue may be said something of.
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org");
        await other.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "to_play" }, cancellationToken: TestContext.Current.CancellationToken);
        await other.PutAsync($"/api/v1/games/{portal}/endless", null, TestContext.Current.CancellationToken);
        await other.PutAsync($"/api/v1/games/{portal}/favourite", null, TestContext.Current.CancellationToken);
        var game = await GameAsync(other, portal);
        Assert.Equal("to_play", Status(game).Value);
        Assert.Equal(JsonValueKind.String, game.GetProperty("endless_since").ValueKind);
        Assert.Equal(JsonValueKind.String, game.GetProperty("favourite_since").ValueKind);
        var mine = await GameAsync(browser, portal);
        Assert.Equal((null, null, null), Status(mine));
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("favourite_since").ValueKind);
    }

    [Fact]
    public async Task Only_a_signed_in_account_says_something_of_a_game_of_the_catalogue()
    {
        await using var app = await StartAsync(new TestClock { Now = Now });
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];
        var unknown = Guid.CreateVersion7();

        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.PutAsJsonAsync($"/api/v1/games/{unknown}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.DeleteAsync($"/api/v1/games/{unknown}/status", TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.PutAsync($"/api/v1/games/{unknown}/endless", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.DeleteAsync($"/api/v1/games/{unknown}/endless", TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.PutAsync($"/api/v1/games/{unknown}/favourite", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.DeleteAsync($"/api/v1/games/{unknown}/favourite", TestContext.Current.CancellationToken).RefusalAsync());

        using var stranger = app.Browser();
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await stranger.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{portal2}/status", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.PutAsync($"/api/v1/games/{portal2}/endless", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{portal2}/endless", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.PutAsync($"/api/v1/games/{portal2}/favourite", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{portal2}/favourite", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task The_routes_are_described()
    {
        await using var app = await StartAsync(new TestClock { Now = Now });
        using var browser = app.Browser();
        var api = await ApiDescription.ReadAsync(browser);
        Assert.Equal(["200", "401", "403", "404", "422"], api.Statuses("/api/v1/games/{id}/status", "put"));
        Assert.Equal(["200", "401", "403", "404"], api.Statuses("/api/v1/games/{id}/status", "delete"));
        Assert.Equal(["200", "401", "403", "404"], api.Statuses("/api/v1/games/{id}/endless", "put"));
        Assert.Equal(["200", "401", "403", "404"], api.Statuses("/api/v1/games/{id}/endless", "delete"));
        Assert.Equal(["200", "401", "403", "404", "422"], api.Statuses("/api/v1/games/{id}/favourite", "put"));
        Assert.Equal(["200", "401", "403", "404"], api.Statuses("/api/v1/games/{id}/favourite", "delete"));

        Assert.Equal(["status", "endless_since", "not_finished", "favourite_since"], api.Fields("GameStandingResponse"));
        Assert.Equal(["value", "set_by", "since"], api.Fields("GameStatusResponse"));
        Assert.Equal(["status", "since"], api.Fields("StatusRequest"));
        Assert.Equal(["since"], api.Fields("FavouriteRequest"));

        // The words are listed, so the front's types know them.
        string[] statuses = ["to_play", "playing", "paused", "finished", "dropped"];
        Assert.Equal(statuses, api.Words("GameStatusResponse", "value"));
        Assert.Equal(["hand", "play"], api.Words("GameStatusResponse", "set_by"));
        Assert.Equal(statuses, api.Words("StatusRequest", "status"));
    }

    /// <summary>A day that does not move: ten days after Portal 2's last session in the recorded library.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 20, 30, 0, TimeSpan.Zero);

    /// <summary>The app on Steam's recorded library, its clock the test's: what the sessions say depends
    /// on the day.</summary>
    private static Task<TestApp> StartAsync(TestClock clock) =>
        new FakeSteam().StartAppAsync(services: services => services.AddSingleton<TimeProvider>(clock));

    /// <summary>A status, from an answer that holds one: its value, who set it, since when; nulls for none.</summary>
    private static (string? Value, string? SetBy, DateTimeOffset? Since) Status(JsonElement answer) =>
        answer.GetProperty("status") is { ValueKind: JsonValueKind.Object } status
            ? (status.GetProperty("value").GetString(), status.GetProperty("set_by").GetString(), status.GetProperty("since").GetDateTimeOffset())
            : (null, null, null);

    private static Task<JsonElement> GameAsync(HttpClient browser, Guid game) => browser.GetAsync($"/api/v1/games/{game}").JsonAsync();

    private static async Task<JsonElement> LibraryGameAsync(HttpClient browser, Guid game) =>
        (await browser.GetAsync("/api/v1/library?limit=500").JsonAsync()).GetProperty("games").EnumerateArray()
            .Single(item => item.GetProperty("game_id").GetGuid() == game);

    /// <summary>A Steam account linked and its library synced. Returns the games by name.</summary>
    private static async Task<Dictionary<string, Guid>> ReadAsync(TestApp app, HttpClient browser)
    {
        await LinkAsync(app, browser);
        await TurnAsync<SyncScheduler>(app);
        return (await browser.GetAsync("/api/v1/library?limit=500").JsonAsync()).GetProperty("games").EnumerateArray()
            .ToDictionary(game => game.GetProperty("name").GetString() ?? "", game => game.GetProperty("game_id").GetGuid());
    }
}
