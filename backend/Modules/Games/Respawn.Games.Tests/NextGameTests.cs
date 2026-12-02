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

/// <summary>The next games: a taste worked out from what the account played, finished, dropped and loved, and
/// the games it has not played through scored against it, the first ones each leading with another feature;
/// a game set aside is left out for a while.</summary>
public sealed class NextGameTests
{
    private const string Roguelike = "1", Metroidvania = "2", OpenWorld = "3", Farming = "4", Horror = "5";

    // Before the library, which reads them.
    private static readonly DateTimeOffset LongAgo = DateTimeOffset.UtcNow.AddYears(-2);
    private static readonly DateTimeOffset Yesterday = DateTimeOffset.UtcNow.AddDays(-1);

    /// <summary>A library made for the taste: what is liked (a roguelike finished, a metroidvania loved, a
    /// metroidvania played long), what is not (farming, dropped), and the games to propose or leave out.</summary>
    private static readonly Game[] Library =
    [
        new("Rogue Finished", 3000, LongAgo, [(Roguelike, 100), (Metroidvania, 50)]),
        new("Hollow Loved", 600, LongAgo, [(Metroidvania, 100), (OpenWorld, 30)]),
        new("Farm Dropped", 30, LongAgo, [(Farming, 100)]),
        new("Metro Played Through", 900, LongAgo, [(Metroidvania, 100)], NormallyHours: 10),
        new("Metro Now", 60, Yesterday, [(Metroidvania, 100)]),
        new("Rogue New", 0, null, [(Roguelike, 100)]),
        new("Rogue Metro New", 0, null, [(Roguelike, 100), (Metroidvania, 20)]),
        new("Metro New", 0, null, [(Metroidvania, 100)]),
        new("Metro Paused", 120, LongAgo, [(Metroidvania, 100)], NormallyHours: 10),
        new("World To Play", 0, null, [(OpenWorld, 100)], Themes: ["Open world"]),
        new("World Untagged", 0, null, [], Themes: ["Open world"]),
        new("Rogue Undated", 20, null, [(Roguelike, 100)]),
        new("Rogue Endless", 0, null, [(Roguelike, 100)]),
        new("Farm New", 0, null, [(Farming, 100)]),
        new("Horror New", 0, null, [(Horror, 100)]),
        new("No Feature", 0, null, []),
    ];

    [Fact]
    public async Task The_games_not_played_through_are_proposed_closest_to_the_taste_first()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Rogue Finished"]}/status", new { status = "finished" });
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Hollow Loved"]}/status", new { status = "finished" });
        await browser.PutAsync($"/api/v1/games/{games["Hollow Loved"]}/favourite", null);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Farm Dropped"]}/status", new { status = "dropped" });
        await browser.PutAsJsonAsync($"/api/v1/games/{games["World To Play"]}/status", new { status = "to_play" });
        await browser.PutAsync($"/api/v1/games/{games["Rogue Endless"]}/endless", null);

        var answer = await NextAsync(browser);
        var proposed = Proposals(answer);

        // Left out: what is played through, being played, finished or dropped by hand, endless, what the taste
        // shares nothing with (farming is disliked, horror unknown), and a game with no feature.
        Assert.Equal(
            ["Metro New", "Metro Paused", "Rogue Metro New", "Rogue New", "Rogue Undated", "World To Play", "World Untagged"],
            proposed.Select(Name).Order(StringComparer.Ordinal));
        Assert.Equal(7, answer.GetProperty("total").GetInt32());
        Assert.Equal(0, answer.GetProperty("set_aside").GetInt32());

        // Each as in the library, with why it is a candidate.
        var paused = proposed.Single(next => Name(next) == "Metro Paused");
        Assert.Equal("paused", paused.GetProperty("kind").GetString());
        Assert.Equal(36000, paused.GetProperty("game").GetProperty("normally_seconds").GetInt32());
        Assert.Equal("to_play", proposed.Single(next => Name(next) == "World To Play").GetProperty("kind").GetString());
        Assert.Equal("never", proposed.Single(next => Name(next) == "Rogue New").GetProperty("kind").GetString());

        // Played with no last session dated (Steam keeps none for the oldest): paused, scored as the same game
        // never launched, less the factor of a paused game.
        var undated = proposed.Single(next => Name(next) == "Rogue Undated");
        Assert.Equal("paused", undated.GetProperty("kind").GetString());
        Assert.Equal(
            Math.Round(proposed.Single(next => Name(next) == "Rogue New").GetProperty("score").GetDouble() * 0.9, 3),
            Math.Round(undated.GetProperty("score").GetDouble(), 3));

        // The best first, but the first ones each lead with another feature: three leads for seven games.
        var scores = proposed.Select(next => next.GetProperty("score").GetDouble()).ToList();
        Assert.Equal(scores.Take(3).OrderDescending(), scores.Take(3));
        Assert.Equal(scores.Skip(3).OrderDescending(), scores.Skip(3));
        Assert.Equal(3, proposed.Take(3).Select(Lead).Distinct().Count());

        // The reason: the features shared with the taste, the heaviest first, and the games played closest. A
        // theme of IGDB named like a tag is the tag.
        var metro = proposed.Single(next => Name(next) == "Metro New").GetProperty("reason");
        Assert.Equal(("store_tag", "steam:" + Metroidvania), Feature(Assert.Single(metro.GetProperty("features").EnumerateArray())));
        Assert.Equal(1, metro.GetProperty("features")[0].GetProperty("share").GetDouble());
        var like = metro.GetProperty("like").EnumerateArray().ToList();
        Assert.Equal(2, like.Count);
        Assert.Equal(games["Hollow Loved"], like[0].GetProperty("game_id").GetGuid());
        Assert.Equal("Hollow Loved", like[0].GetProperty("name").GetString());
        Assert.Equal(600 * 60, like[0].GetProperty("playtime_seconds").GetInt64());
        var world = proposed.Single(next => Name(next) == "World To Play").GetProperty("reason").GetProperty("features");
        Assert.Equal(("store_tag", "steam:" + OpenWorld), Feature(Assert.Single(world.EnumerateArray())));

        // And so it is in a game that has no tag at all: the theme meets the taste the tag fed.
        var untagged = proposed.Single(next => Name(next) == "World Untagged").GetProperty("reason").GetProperty("features");
        Assert.Equal(("store_tag", "steam:" + OpenWorld), Feature(Assert.Single(untagged.EnumerateArray())));
        var rogueMetro = proposed.Single(next => Name(next) == "Rogue Metro New").GetProperty("reason").GetProperty("features");
        Assert.Equal(2, rogueMetro.GetArrayLength());
        Assert.Equal(1, Math.Round(rogueMetro.EnumerateArray().Sum(feature => feature.GetProperty("share").GetDouble()), 3));

        // In parts.
        var part = await NextAsync(browser, "?offset=1&limit=2");
        Assert.Equal(7, part.GetProperty("total").GetInt32());
        Assert.Equal((1, 2), (part.GetProperty("offset").GetInt32(), part.GetProperty("limit").GetInt32()));
        Assert.Equal(proposed.Skip(1).Take(2).Select(Name), Proposals(part).Select(Name));
        Assert.Equal(10, (await NextAsync(browser)).GetProperty("limit").GetInt32());
        foreach (var query in new[] { "?limit=0", "?limit=101", "?offset=-1" })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, await browser.GetAsync("/api/v1/library/next-games" + query).StatusAsync());
        }

        // Another account sees none of it.
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org");
        Assert.Equal(0, (await NextAsync(other)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_game_set_aside_is_left_out_until_taken_back()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser);
        var first = Proposals(await NextAsync(browser))[0];
        var id = first.GetProperty("game").GetProperty("game_id").GetGuid();
        var total = (await NextAsync(browser)).GetProperty("total").GetInt32();

        // Set aside, twice: left out, and counted.
        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal(HttpStatusCode.NoContent, await browser.PutAsync($"/api/v1/games/{id}/set-aside", null).StatusAsync());
        }

        var aside = await NextAsync(browser);
        Assert.Equal(total - 1, aside.GetProperty("total").GetInt32());
        Assert.Equal(1, aside.GetProperty("set_aside").GetInt32());
        Assert.DoesNotContain(id, Proposals(aside).Select(next => next.GetProperty("game").GetProperty("game_id").GetGuid()));

        // Another account's proposals are its own.
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org");
        Assert.Equal(0, (await NextAsync(other)).GetProperty("set_aside").GetInt32());

        // Taken back, twice: proposed again at once.
        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/games/{id}/set-aside").StatusAsync());
        }

        var back = await NextAsync(browser);
        Assert.Equal(total, back.GetProperty("total").GetInt32());
        Assert.Equal(0, back.GetProperty("set_aside").GetInt32());
        Assert.Equal(id, Proposals(back)[0].GetProperty("game").GetProperty("game_id").GetGuid());

        // Set aside 30 days ago or more: proposed again.
        await browser.PutAsync($"/api/v1/games/{id}/set-aside", null);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            await db.SetAside.ExecuteUpdateAsync(row => row.SetProperty(s => s.SetAt, DateTimeOffset.UtcNow.AddDays(-30).AddMinutes(-1)));
        }

        Assert.Equal(total, (await NextAsync(browser)).GetProperty("total").GetInt32());

        // Whatever the game, a game the catalogue does not know is refused; a stranger, before anything.
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.PutAsync($"/api/v1/games/{Guid.CreateVersion7()}/set-aside", null).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.DeleteAsync($"/api/v1/games/{Guid.CreateVersion7()}/set-aside").RefusalAsync());
        using var stranger = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.GetAsync("/api/v1/library/next-games").StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.PutAsync($"/api/v1/games/{games["Rogue New"]}/set-aside", null).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{games["Rogue New"]}/set-aside").StatusAsync());
    }

    [Fact]
    public async Task A_game_played_whose_features_every_game_has_says_nothing()
    {
        // Every game is a roguelike: the first game played is made of nothing rare and says nothing of the
        // taste, which the second still makes of the metroidvania.
        Game[] library =
        [
            new("Rogue Played", 600, LongAgo, [(Roguelike, 100)], NormallyHours: 5, Themes: ["Roguelike"]),
            new("Rogue Metro Played", 600, LongAgo, [(Roguelike, 100), (Metroidvania, 100)], NormallyHours: 5),
            new("Rogue Metro New", 0, null, [(Roguelike, 100), (Metroidvania, 100)]),
        ];
        await using var app = await StartAsync(library);
        using var browser = app.Browser();
        await ReadAsync(app, browser, library);

        var answer = await NextAsync(browser);
        var next = Assert.Single(Proposals(answer));
        Assert.Equal("Rogue Metro New", Name(next));
        Assert.True(double.IsFinite(next.GetProperty("score").GetDouble()));
        Assert.Equal(("store_tag", "steam:" + Metroidvania), Lead(next));
    }

    [Fact]
    public async Task The_routes_are_described()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var document = await browser.GetAsync("/api/v1/openapi.json").JsonAsync();
        var paths = document.GetProperty("paths");
        string[] StatusesOf(string path, string method) =>
            [.. paths.GetProperty(path).GetProperty(method).GetProperty("responses").EnumerateObject().Select(response => response.Name).Order()];
        Assert.Equal(["200", "401", "422"], StatusesOf("/api/v1/library/next-games", "get"));
        Assert.Equal(["204", "401", "403", "404"], StatusesOf("/api/v1/games/{id}/set-aside", "put"));
        Assert.Equal(["204", "401", "403", "404"], StatusesOf("/api/v1/games/{id}/set-aside", "delete"));

        var schemas = document.GetProperty("components").GetProperty("schemas");
        string[] Fields(string schema) =>
            [.. schemas.GetProperty(schema).GetProperty("properties").EnumerateObject().Select(field => field.Name)];
        Assert.Equal(["total", "offset", "limit", "set_aside", "games"], Fields("NextGamesResponse"));
        Assert.Equal(["game", "kind", "score", "reason"], Fields("NextGameResponse"));
        Assert.Equal(["features", "like"], Fields("NextGameReasonResponse"));
        Assert.Equal(["kind", "key", "share"], Fields("ReasonFeatureResponse"));
        Assert.Equal(["game_id", "name", "playtime_seconds"], Fields("LikeGameResponse"));
    }

    /// <summary>A game of the crafted library.</summary>
    /// <param name="Tags">Its Steam tags and their weight, the heaviest first.</param>
    private sealed record Game(
        string Name,
        int Minutes,
        DateTimeOffset? LastPlayed,
        (string Id, int Weight)[] Tags,
        int? NormallyHours = null,
        string[]? Themes = null);

    private static Task<TestApp> StartAsync(Game[]? library = null) =>
        new FakeSteam { Body = OwnedGames(library ?? Library) }.StartAppAsync();

    private static string OwnedGames(Game[] library) =>
        JsonSerializer.Serialize(new
        {
            response = new
            {
                game_count = library.Length,
                games = library.Select((game, index) => new
                {
                    appid = 1000 + index,
                    name = game.Name,
                    playtime_forever = game.Minutes,
                    rtime_last_played = game.LastPlayed?.ToUnixTimeSeconds() ?? 0,
                }),
            },
        });

    private static async Task<JsonElement> NextAsync(HttpClient browser, string query = "") =>
        await browser.GetAsync("/api/v1/library/next-games" + query).JsonAsync();

    private static List<JsonElement> Proposals(JsonElement answer) => [.. answer.GetProperty("games").EnumerateArray()];

    private static string Name(JsonElement next) => next.GetProperty("game").GetProperty("name").GetString() ?? "";

    private static (string Kind, string Key) Feature(JsonElement feature) =>
        (feature.GetProperty("kind").GetString() ?? "", feature.GetProperty("key").GetString() ?? "");

    private static (string Kind, string Key) Lead(JsonElement next) => Feature(next.GetProperty("reason").GetProperty("features")[0]);

    /// <summary>The library synced, then what IGDB and the stores' players would say of it, written as their
    /// schedules would have. Returns the games by name.</summary>
    private static async Task<Dictionary<string, Guid>> ReadAsync(TestApp app, HttpClient browser, Game[]? library = null)
    {
        library ??= Library;
        await LinkAsync(app, browser);
        await TurnAsync<SyncScheduler>(app);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var entries = await db.StoreEntries.ToDictionaryAsync(entry => entry.ExternalId);
        foreach (var (id, name) in new[] { (Roguelike, "Roguelike"), (Metroidvania, "Metroidvania"), (OpenWorld, "Open World"), (Farming, "Farming Sim"), (Horror, "Horror") })
        {
            db.StoreTagNames.Add(new StoreTagNameRow { Source = "steam", TagId = id, Language = "en", Name = name, ReadAt = DateTimeOffset.UtcNow });
        }

        foreach (var (game, index) in library.Select((game, index) => (game, index)))
        {
            var entry = entries[(1000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture)];
            foreach (var (tag, rank) in game.Tags.Select((tag, rank) => (tag, rank)))
            {
                db.StoreEntryTags.Add(new StoreEntryTagRow { StoreEntryId = entry.Id, TagId = tag.Id, Weight = tag.Weight, Rank = rank });
            }

            if (game.NormallyHours is not null || game.Themes is not null)
            {
                db.IgdbGames.Add(new IgdbGameRow
                {
                    IgdbId = 5000 + index,
                    Name = game.Name,
                    Themes = [.. game.Themes ?? []],
                    NormallySeconds = game.NormallyHours * 3600,
                    ReadAt = DateTimeOffset.UtcNow,
                });
                entry.IgdbId = 5000 + index;
            }
        }

        await db.SaveChangesAsync();
        return entries.Values.ToDictionary(entry => entry.Name ?? "", entry => entry.GameId);
    }
}
