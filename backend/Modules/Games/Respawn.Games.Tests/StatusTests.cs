using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Respawn.Games.Api;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>What an account says of a game: a status set by hand, and that the game has no end. Its own,
/// on the game's page and in its library, every other account seeing nothing of it.</summary>
public sealed class StatusTests
{
    [Fact]
    public async Task An_account_sets_a_status_by_hand_for_itself_alone_and_takes_it_away()
    {
        await using var app = await new FakeSteam().StartAppAsync();
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];

        // Nothing said yet.
        Assert.Equal((null, null, null), Status(await GameAsync(browser, portal2)));
        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(browser, portal2)).GetProperty("status").ValueKind);

        var set = await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status = "finished" }).JsonAsync();
        Assert.Equal(("finished", "hand"), (Status(set).Value, Status(set).SetBy));
        Assert.Equal(JsonValueKind.Null, set.GetProperty("endless_since").ValueKind);
        Assert.Equal(Status(set), Status(await GameAsync(browser, portal2)));
        Assert.Equal(Status(set), Status(await LibraryGameAsync(browser, portal2)));

        // The same status again is no change: it keeps its date. Another one is set from now.
        var again = await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status = "finished" }).JsonAsync();
        Assert.Equal(Status(set), Status(again));
        var dropped = await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status = "dropped" }).JsonAsync();
        Assert.Equal(("dropped", "hand"), (Status(dropped).Value, Status(dropped).SetBy));
        Assert.True(Status(dropped).Since >= Status(set).Since);

        // Another account sees none.
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org");
        Assert.Equal((null, null, null), Status(await GameAsync(other, portal2)));

        // Taken away, twice: the second changes nothing.
        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal((null, null, null), Status(await browser.DeleteAsync($"/api/v1/games/{portal2}/status").JsonAsync()));
        }

        Assert.Equal((null, null, null), Status(await GameAsync(browser, portal2)));
        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(browser, portal2)).GetProperty("status").ValueKind);
    }

    [Fact]
    public async Task Every_status_is_set_and_only_those()
    {
        await using var app = await new FakeSteam().StartAppAsync();
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];

        foreach (var status in new[] { "to_play", "playing", "paused", "finished", "dropped" })
        {
            var set = await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status }).JsonAsync();
            Assert.Equal(status, Status(set).Value);
        }

        foreach (var body in new object[] { new { status = "done" }, new { status = "Finished" }, new { } })
        {
            Assert.Equal(
                HttpStatusCode.UnprocessableEntity,
                await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", body).StatusAsync());
        }

        Assert.Equal("dropped", Status(await GameAsync(browser, portal2)).Value);
    }

    [Fact]
    public async Task A_game_has_no_end_apart_from_its_status()
    {
        await using var app = await new FakeSteam().StartAppAsync();
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];

        var marked = await browser.PutAsync($"/api/v1/games/{portal2}/endless", null).JsonAsync();
        var since = marked.GetProperty("endless_since").GetDateTimeOffset();
        Assert.Equal((null, null, null), Status(marked));

        // Said again, it keeps its date; a status set meanwhile leaves it as it is.
        Assert.Equal(since, (await browser.PutAsync($"/api/v1/games/{portal2}/endless", null).JsonAsync()).GetProperty("endless_since").GetDateTimeOffset());
        var playing = await browser.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status = "playing" }).JsonAsync();
        Assert.Equal(since, playing.GetProperty("endless_since").GetDateTimeOffset());
        Assert.Equal(since, (await GameAsync(browser, portal2)).GetProperty("endless_since").GetDateTimeOffset());
        Assert.Equal(since, (await LibraryGameAsync(browser, portal2)).GetProperty("endless_since").GetDateTimeOffset());

        // Taken back, twice; the status stays.
        foreach (var _ in new[] { 1, 2 })
        {
            var back = await browser.DeleteAsync($"/api/v1/games/{portal2}/endless").JsonAsync();
            Assert.Equal(JsonValueKind.Null, back.GetProperty("endless_since").ValueKind);
            Assert.Equal("playing", Status(back).Value);
        }

        Assert.Equal(JsonValueKind.Null, (await LibraryGameAsync(browser, portal2)).GetProperty("endless_since").ValueKind);
    }

    [Fact]
    public async Task A_game_out_of_the_library_has_a_status_too()
    {
        await using var app = await new FakeSteam().StartAppAsync();
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];

        // Another account, which owns nothing: any game of the catalogue may be said something of.
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org");
        await other.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status = "to_play" });
        await other.PutAsync($"/api/v1/games/{portal2}/endless", null);
        var game = await GameAsync(other, portal2);
        Assert.Equal("to_play", Status(game).Value);
        Assert.Equal(JsonValueKind.String, game.GetProperty("endless_since").ValueKind);
        Assert.Equal((null, null, null), Status(await GameAsync(browser, portal2)));
    }

    [Fact]
    public async Task Only_a_signed_in_account_says_something_of_a_game_of_the_catalogue()
    {
        await using var app = await new FakeSteam().StartAppAsync();
        using var browser = app.Browser();
        var portal2 = (await ReadAsync(app, browser))["Portal 2"];
        var unknown = Guid.CreateVersion7();

        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.PutAsJsonAsync($"/api/v1/games/{unknown}/status", new { status = "finished" }).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.DeleteAsync($"/api/v1/games/{unknown}/status").RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.PutAsync($"/api/v1/games/{unknown}/endless", null).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_game"), await browser.DeleteAsync($"/api/v1/games/{unknown}/endless").RefusalAsync());

        using var stranger = app.Browser();
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await stranger.PutAsJsonAsync($"/api/v1/games/{portal2}/status", new { status = "finished" }).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{portal2}/status").StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.PutAsync($"/api/v1/games/{portal2}/endless", null).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{portal2}/endless").StatusAsync());
    }

    [Fact]
    public async Task The_routes_are_described()
    {
        await using var app = await new FakeSteam().StartAppAsync();
        using var browser = app.Browser();
        var document = await browser.GetAsync("/api/v1/openapi.json").JsonAsync();
        var paths = document.GetProperty("paths");
        string[] StatusesOf(string path, string method) =>
            [.. paths.GetProperty(path).GetProperty(method).GetProperty("responses").EnumerateObject().Select(response => response.Name).Order()];
        Assert.Equal(["200", "401", "403", "404", "422"], StatusesOf("/api/v1/games/{id}/status", "put"));
        Assert.Equal(["200", "401", "403", "404"], StatusesOf("/api/v1/games/{id}/status", "delete"));
        Assert.Equal(["200", "401", "403", "404"], StatusesOf("/api/v1/games/{id}/endless", "put"));
        Assert.Equal(["200", "401", "403", "404"], StatusesOf("/api/v1/games/{id}/endless", "delete"));

        var schemas = document.GetProperty("components").GetProperty("schemas");
        string[] Fields(string schema) =>
            [.. schemas.GetProperty(schema).GetProperty("properties").EnumerateObject().Select(field => field.Name)];
        Assert.Equal(["status", "endless_since"], Fields("GameStandingResponse"));
        Assert.Equal(["value", "set_by", "since"], Fields("GameStatusResponse"));
        Assert.Equal(["status"], Fields("StatusRequest"));
    }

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
