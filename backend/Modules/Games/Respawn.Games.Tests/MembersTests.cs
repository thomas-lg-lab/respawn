using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>What the other members share with an account: who shares what, and a member's library holding
/// only what the parts they share show. Accounts says who shares what; nothing here is written.</summary>
public sealed class MembersTests
{
    [Fact]
    public async Task A_member_s_library_shows_each_part_only_while_it_is_shared()
    {
        await using var app = await StartAsync();
        using var sharer = app.Browser();
        var games = await ReadAsync(app, sharer);
        var (portal, portal2) = (games["Portal"], games["Portal 2"]);
        var sharerId = await IdAsync(sharer);
        await sharer.PutAsJsonAsync($"/api/v1/games/{portal}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken);
        await sharer.PutAsync($"/api/v1/games/{portal2}/favourite", null, TestContext.Current.CancellationToken);
        await sharer.PutAsync($"/api/v1/games/{portal2}/endless", null, TestContext.Current.CancellationToken);
        using var viewer = await ViewerAsync(app);

        // Nothing shared: nobody listed, and the library is refused as if the account did not exist.
        Assert.Empty((await viewer.GetAsync("/api/v1/members", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("members").EnumerateArray());
        Assert.Equal("unknown_member", await RefusalAsync(viewer, sharerId));

        // The library alone: the games and their time, nothing said of them, nothing of when they were played.
        await ShareAsync(sharer, "library");
        Assert.Equal([("First", true, false, false)], await MembersAsync(viewer));
        var library = await viewer.GetAsync($"/api/v1/members/{sharerId}/library?limit=500", TestContext.Current.CancellationToken).JsonAsync();
        var own = await sharer.GetAsync("/api/v1/library?limit=500", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(own.GetProperty("total").GetInt32(), library.GetProperty("total").GetInt32());
        Assert.Equal(("First", true), (library.GetProperty("member").GetProperty("display_name").GetString(), library.GetProperty("member").GetProperty("library").GetBoolean()));
        var seen = Game(library, portal2);
        Assert.Equal(Game(own, portal2).GetProperty("playtime_seconds").GetInt64(), seen.GetProperty("playtime_seconds").GetInt64());
        Assert.Equal(["steam"], seen.GetProperty("stores").EnumerateArray().Select(store => store.GetString()));
        AssertNull(seen, "last_played_at", "recent_playtime_seconds", "status", "favourite_since", "endless_since");
        AssertNull(Game(library, portal), "status");

        // With the opinions: the status set by hand, the favourite and the endless mark.
        await ShareAsync(sharer, "opinions");
        library = await viewer.GetAsync($"/api/v1/members/{sharerId}/library?limit=500", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("finished", "hand"), Status(Game(library, portal)));
        Assert.Equal(JsonValueKind.String, Game(library, portal2).GetProperty("favourite_since").ValueKind);
        Assert.Equal(JsonValueKind.String, Game(library, portal2).GetProperty("endless_since").ValueKind);
        AssertNull(Game(library, portal2), "last_played_at", "status");

        // The activity without the opinions: when it was played, and the status play gives, never the one set by hand.
        await sharer.DeleteAsync("/api/v1/me/shares/opinions", TestContext.Current.CancellationToken);
        await ShareAsync(sharer, "activity");
        Assert.Equal([("First", true, false, true)], await MembersAsync(viewer));
        library = await viewer.GetAsync($"/api/v1/members/{sharerId}/library?limit=500", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(Game(own, portal2).GetProperty("last_played_at").GetDateTimeOffset(), Game(library, portal2).GetProperty("last_played_at").GetDateTimeOffset());
        Assert.Equal(("playing", "play"), Status(Game(library, portal2)));
        AssertNull(Game(library, portal), "status");
        AssertNull(Game(library, portal2), "favourite_since", "endless_since");

        // The library taken back: the activity is still listed, the library refused again.
        await sharer.DeleteAsync("/api/v1/me/shares/library", TestContext.Current.CancellationToken);
        Assert.Equal([("First", false, false, true)], await MembersAsync(viewer));
        Assert.Equal("unknown_member", await RefusalAsync(viewer, sharerId));
    }

    [Fact]
    public async Task An_account_never_sees_itself_nor_an_account_that_does_not_exist()
    {
        await using var app = await StartAsync();
        using var sharer = app.Browser();
        await ReadAsync(app, sharer);
        await ShareAsync(sharer, "library");
        var sharerId = await IdAsync(sharer);

        Assert.Empty((await sharer.GetAsync("/api/v1/members", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("members").EnumerateArray());
        Assert.Equal("unknown_member", await RefusalAsync(sharer, sharerId));
        using var viewer = await ViewerAsync(app);
        var nobody = await viewer.GetAsync($"/api/v1/members/{Guid.NewGuid()}/library", TestContext.Current.CancellationToken);
        var refused = await viewer.GetAsync($"/api/v1/members/{await IdAsync(viewer)}/library", TestContext.Current.CancellationToken);
        Assert.Equal(await nobody.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_member_s_library_is_put_in_order_by_name_or_time_and_never_by_the_last_session()
    {
        await using var app = await StartAsync();
        using var sharer = app.Browser();
        await ReadAsync(app, sharer);
        await ShareAsync(sharer, "library");
        await ShareAsync(sharer, "activity");
        var sharerId = await IdAsync(sharer);
        using var viewer = await ViewerAsync(app);

        foreach (var sort in new[] { "name", "playtime" })
        {
            Assert.Equal(
                Names(await sharer.GetAsync($"/api/v1/library?sort={sort}&limit=500", TestContext.Current.CancellationToken).JsonAsync()),
                Names(await viewer.GetAsync($"/api/v1/members/{sharerId}/library?sort={sort}&limit=500", TestContext.Current.CancellationToken).JsonAsync()));
        }

        var page = await viewer.GetAsync($"/api/v1/members/{sharerId}/library?offset=1&limit=2", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal((1, 2, 2), (page.GetProperty("offset").GetInt32(), page.GetProperty("limit").GetInt32(), page.GetProperty("games").GetArrayLength()));
        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            await viewer.GetAsync($"/api/v1/members/{sharerId}/library?sort=last_played", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task The_routes_are_described()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var api = await ApiDescription.ReadAsync(browser);
        Assert.Equal(["200", "401"], api.Statuses("/api/v1/members"));
        Assert.Equal(["200", "401", "404", "422"], api.Statuses("/api/v1/members/{id}/library"));
        Assert.Equal(["account_id", "display_name", "library", "opinions", "activity"], api.Fields("MemberResponse"));
        Assert.Equal(
            ["game_id", "name", "stores", "playtime_seconds", "recent_playtime_seconds", "last_played_at", "genres", "themes", "normally_seconds", "store_tags", "status", "endless_since", "favourite_since"],
            api.Fields("MemberGameResponse"));
    }

    /// <summary>Ten days after Portal 2's last session in the recorded library: it is being played.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 20, 30, 0, TimeSpan.Zero);

    private static Task<TestApp> StartAsync() =>
        new FakeSteam().StartAppAsync(services: services => services.AddSingleton<TimeProvider>(new TestClock { Now = Now }));

    private static async Task<Dictionary<string, Guid>> ReadAsync(TestApp app, HttpClient browser)
    {
        await LinkAsync(app, browser);
        await TurnAsync<SyncScheduler>(app);
        return await GamesAsync(browser);
    }

    /// <summary>A second account of the instance, with no library: it is in the default group with the first.</summary>
    private static async Task<HttpClient> ViewerAsync(TestApp app)
    {
        TestDatabase.OpenRegistration();
        var browser = app.Browser();
        await browser.RegisterAsync("second@example.org", "Second");
        return browser;
    }

    private static Task ShareAsync(HttpClient browser, string scope) =>
        browser.PutAsync($"/api/v1/me/shares/{scope}", null, TestContext.Current.CancellationToken);

    private static async Task<Guid> IdAsync(HttpClient browser) =>
        (await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("id").GetGuid();

    private static async Task<(string?, bool, bool, bool)[]> MembersAsync(HttpClient browser) =>
        [.. (await browser.GetAsync("/api/v1/members", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("members").EnumerateArray().Select(member => (
            member.GetProperty("display_name").GetString(),
            member.GetProperty("library").GetBoolean(),
            member.GetProperty("opinions").GetBoolean(),
            member.GetProperty("activity").GetBoolean()))];

    private static async Task<string?> RefusalAsync(HttpClient browser, Guid member)
    {
        var answer = await browser.GetAsync($"/api/v1/members/{member}/library", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        return (await answer.JsonAsync()).GetProperty("error").GetProperty("code").GetString();
    }

    private static JsonElement Game(JsonElement library, Guid game) =>
        library.GetProperty("games").EnumerateArray().Single(item => item.GetProperty("game_id").GetGuid() == game);

    private static string?[] Names(JsonElement library) =>
        [.. library.GetProperty("games").EnumerateArray().Select(game => game.GetProperty("name").GetString())];

    private static (string?, string?) Status(JsonElement game) =>
        (game.GetProperty("status").GetProperty("value").GetString(), game.GetProperty("status").GetProperty("set_by").GetString());

    private static void AssertNull(JsonElement game, params string[] fields)
    {
        foreach (var field in fields)
        {
            Assert.True(game.GetProperty(field).ValueKind == JsonValueKind.Null, $"{field} should be null, was {game.GetProperty(field)}");
        }
    }
}
