using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Ports;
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
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Rogue Finished"]}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Hollow Loved"]}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken);
        await browser.PutAsync($"/api/v1/games/{games["Hollow Loved"]}/favourite", null, TestContext.Current.CancellationToken);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Farm Dropped"]}/status", new { status = "dropped" }, cancellationToken: TestContext.Current.CancellationToken);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["World To Play"]}/status", new { status = "to_play" }, cancellationToken: TestContext.Current.CancellationToken);
        await browser.PutAsync($"/api/v1/games/{games["Rogue Endless"]}/endless", null, TestContext.Current.CancellationToken);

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

        // Each with the tags its store's players gave, as in the library.
        Assert.Equal(["steam:" + Roguelike, "steam:" + Metroidvania], Words(proposed.Single(next => Name(next) == "Rogue Metro New").GetProperty("game").GetProperty("store_tags")));
        Assert.Empty(proposed.Single(next => Name(next) == "World Untagged").GetProperty("game").GetProperty("store_tags").EnumerateArray());

        // In parts: each part says its games as the whole list does, reason and tags included, the last one
        // cut short.
        var part = await NextAsync(browser, "?offset=1&limit=2");
        Assert.Equal(7, part.GetProperty("total").GetInt32());
        Assert.Equal((1, 2), (part.GetProperty("offset").GetInt32(), part.GetProperty("limit").GetInt32()));
        Assert.Equal(proposed.Skip(1).Take(2).Select(next => next.GetRawText()), Proposals(part).Select(next => next.GetRawText()));
        Assert.Equal(proposed.Skip(5).Select(next => next.GetRawText()), Proposals(await NextAsync(browser, "?offset=5&limit=10")).Select(next => next.GetRawText()));
        Assert.Empty(Proposals(await NextAsync(browser, "?offset=7")));
        Assert.Equal(10, (await NextAsync(browser)).GetProperty("limit").GetInt32());
        foreach (var query in new[] { "?limit=0", "?limit=101", "?offset=-1" })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, await browser.GetAsync("/api/v1/library/next-games" + query, TestContext.Current.CancellationToken).StatusAsync());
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
            Assert.Equal(HttpStatusCode.NoContent, await browser.PutAsync($"/api/v1/games/{id}/set-aside", null, TestContext.Current.CancellationToken).StatusAsync());
        }

        var aside = await NextAsync(browser);
        Assert.Equal(total - 1, aside.GetProperty("total").GetInt32());
        Assert.Equal(1, aside.GetProperty("set_aside").GetInt32());
        Assert.DoesNotContain(id, Proposals(aside).Select(next => next.GetProperty("game").GetProperty("game_id").GetGuid()));

        // Listed, as in the library, with when it may be proposed again. A filter does not change the count.
        var listed = Assert.Single(await SetAsideAsync(browser));
        Assert.Equal(id, listed.GetProperty("game").GetProperty("game_id").GetGuid());
        Assert.Equal(first.GetProperty("game").GetProperty("name").GetString(), listed.GetProperty("game").GetProperty("name").GetString());
        Assert.Equal(
            TimeSpan.FromDays(30),
            listed.GetProperty("until").GetDateTimeOffset() - listed.GetProperty("set_at").GetDateTimeOffset());
        Assert.Equal(1, (await NextAsync(browser, "?kind=paused")).GetProperty("set_aside").GetInt32());

        // Two set aside: the last first.
        var second = Proposals(aside)[0].GetProperty("game").GetProperty("game_id").GetGuid();
        await browser.PutAsync($"/api/v1/games/{second}/set-aside", null, TestContext.Current.CancellationToken);
        Assert.Equal([second, id], (await SetAsideAsync(browser)).Select(game => game.GetProperty("game").GetProperty("game_id").GetGuid()));
        Assert.Equal(2, (await NextAsync(browser)).GetProperty("set_aside").GetInt32());

        // One finished, or said to have no end, since: it would not be proposed anyway, so it waits for nothing.
        await browser.PutAsJsonAsync($"/api/v1/games/{second}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([id], (await SetAsideAsync(browser)).Select(game => game.GetProperty("game").GetProperty("game_id").GetGuid()));
        Assert.Equal(1, (await NextAsync(browser)).GetProperty("set_aside").GetInt32());
        await browser.DeleteAsync($"/api/v1/games/{second}/status", TestContext.Current.CancellationToken);
        await browser.PutAsync($"/api/v1/games/{second}/endless", null, TestContext.Current.CancellationToken);
        Assert.Equal([id], (await SetAsideAsync(browser)).Select(game => game.GetProperty("game").GetProperty("game_id").GetGuid()));
        Assert.Equal(1, (await NextAsync(browser)).GetProperty("set_aside").GetInt32());
        await browser.DeleteAsync($"/api/v1/games/{second}/endless", TestContext.Current.CancellationToken);
        Assert.Equal(2, (await NextAsync(browser)).GetProperty("set_aside").GetInt32());
        await browser.DeleteAsync($"/api/v1/games/{second}/set-aside", TestContext.Current.CancellationToken);

        // Another account's proposals are its own, even of the same library: what one sets aside, the other
        // is still proposed.
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await LinkAsync(app, other, "76561190000000002", "second@example.org");
        await TurnAsync<SyncScheduler>(app);
        var theirs = await NextAsync(other);
        Assert.Equal((total, 0), (theirs.GetProperty("total").GetInt32(), theirs.GetProperty("set_aside").GetInt32()));
        Assert.Contains(id, Proposals(theirs).Select(next => next.GetProperty("game").GetProperty("game_id").GetGuid()));
        Assert.Empty(await SetAsideAsync(other));
        Assert.Equal(HttpStatusCode.NoContent, await other.PutAsync($"/api/v1/games/{second}/set-aside", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(1, (await NextAsync(other)).GetProperty("set_aside").GetInt32());
        Assert.Equal([second], (await SetAsideAsync(other)).Select(game => game.GetProperty("game").GetProperty("game_id").GetGuid()));
        Assert.Equal(1, (await NextAsync(browser)).GetProperty("set_aside").GetInt32());
        Assert.Equal([id], (await SetAsideAsync(browser)).Select(game => game.GetProperty("game").GetProperty("game_id").GetGuid()));
        Assert.Equal(HttpStatusCode.NoContent, await other.DeleteAsync($"/api/v1/games/{second}/set-aside", TestContext.Current.CancellationToken).StatusAsync());

        // Taken back, twice: proposed again at once.
        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/games/{id}/set-aside", TestContext.Current.CancellationToken).StatusAsync());
        }

        var back = await NextAsync(browser);
        Assert.Equal(total, back.GetProperty("total").GetInt32());
        Assert.Equal(0, back.GetProperty("set_aside").GetInt32());
        Assert.Equal(id, Proposals(back)[0].GetProperty("game").GetProperty("game_id").GetGuid());
        Assert.Empty(await SetAsideAsync(browser));

        // Set aside again, its 30 days start again: 29 days into them, it is set aside from today.
        await browser.PutAsync($"/api/v1/games/{id}/set-aside", null, TestContext.Current.CancellationToken);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            await db.SetAside.ExecuteUpdateAsync(row => row.SetProperty(s => s.SetAt, s => s.SetAt.AddDays(-29)), cancellationToken: TestContext.Current.CancellationToken);
        }

        var waiting = Assert.Single(await SetAsideAsync(browser)).GetProperty("until").GetDateTimeOffset();
        await browser.PutAsync($"/api/v1/games/{id}/set-aside", null, TestContext.Current.CancellationToken);
        var again = Assert.Single(await SetAsideAsync(browser)).GetProperty("until").GetDateTimeOffset();
        Assert.True(again - waiting > TimeSpan.FromDays(28), $"set aside again until {again}, was until {waiting}");

        // Set aside 30 days ago or more: proposed again.
        await browser.PutAsync($"/api/v1/games/{id}/set-aside", null, TestContext.Current.CancellationToken);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            await db.SetAside.ExecuteUpdateAsync(row => row.SetProperty(s => s.SetAt, DateTimeOffset.UtcNow.AddDays(-30).AddMinutes(-1)), cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.Equal(total, (await NextAsync(browser)).GetProperty("total").GetInt32());
        Assert.Empty(await SetAsideAsync(browser));

        // Whatever the game, a game the catalogue does not know is refused; a stranger, before anything.
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.PutAsync($"/api/v1/games/{Guid.CreateVersion7()}/set-aside", null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.DeleteAsync($"/api/v1/games/{Guid.CreateVersion7()}/set-aside", TestContext.Current.CancellationToken).RefusalAsync());
        using var stranger = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.GetAsync("/api/v1/library/next-games", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.GetAsync("/api/v1/library/set-aside", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.PutAsync($"/api/v1/games/{games["Rogue New"]}/set-aside", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await stranger.DeleteAsync($"/api/v1/games/{games["Rogue New"]}/set-aside", TestContext.Current.CancellationToken).StatusAsync());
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
    public async Task A_paused_game_comes_after_the_same_game_never_launched_even_under_zero()
    {
        // A roguelike liked a little, farming dropped: two farming games with a touch of roguelike share a little
        // with the taste and score under zero. Paused by hand, one of them says nothing of the taste.
        Game[] library =
        [
            new("Rogue Liked", 61, LongAgo, [(Roguelike, 100)], NormallyHours: 1),
            new("Farm Dropped", 30, LongAgo, [(Farming, 100)]),
            new("Farm Rogue A Paused", 0, null, [(Farming, 100), (Roguelike, 10)]),
            new("Farm Rogue B New", 0, null, [(Farming, 100), (Roguelike, 10)]),
            new("Horror New", 0, null, [(Horror, 100)]),
        ];
        await using var app = await StartAsync(library);
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser, library);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Farm Dropped"]}/status", new { status = "dropped" }, cancellationToken: TestContext.Current.CancellationToken);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Farm Rogue A Paused"]}/status", new { status = "paused" }, cancellationToken: TestContext.Current.CancellationToken);

        var proposed = Proposals(await NextAsync(browser));
        Assert.Equal(["Farm Rogue B New", "Farm Rogue A Paused"], proposed.Select(Name));
        var (never, paused) = (proposed[0].GetProperty("score").GetDouble(), proposed[1].GetProperty("score").GetDouble());
        Assert.True(never < 0);
        Assert.Equal(Math.Round(never / 0.9, 3), Math.Round(paused, 3));
    }

    [Fact]
    public async Task The_proposals_are_kept_by_length_and_kind_in_the_order_of_the_whole_list()
    {
        // The same roguelike at every length, and one paused: the taste is the one played through. A horror game
        // keeps the roguelike rare enough to weigh, and shares nothing with the taste.
        Game[] library =
        [
            new("Horror New", 0, null, [(Horror, 100)]),
            new("Rogue Played Through", 900, LongAgo, [(Roguelike, 100)], NormallyHours: 5),
            new("Rogue Short", 0, null, [(Roguelike, 100)], NormallyHours: 9),
            new("Rogue Medium", 0, null, [(Roguelike, 100)], NormallyHours: 10),
            new("Rogue Thirty", 0, null, [(Roguelike, 100)], NormallyHours: 30),
            new("Rogue Long", 0, null, [(Roguelike, 100)], NormallyHours: 31),
            new("Rogue Endless Length", 0, null, [(Roguelike, 100)], NormallyHours: 201),
            new("Rogue Unknown", 0, null, [(Roguelike, 100)]),
            new("Rogue Paused", 120, LongAgo, [(Roguelike, 100)], NormallyHours: 20),
        ];
        await using var app = await StartAsync(library);
        using var browser = app.Browser();
        await ReadAsync(app, browser, library);

        var all = Proposals(await NextAsync(browser)).Select(Name).ToList();
        Assert.Equal(7, all.Count);
        async Task<List<string>> Kept(string query, params string[] games)
        {
            var answer = await NextAsync(browser, query);
            var names = Proposals(answer).Select(Name).ToList();
            Assert.Equal(all.Where(games.Contains), names);
            Assert.Equal(games.Length, answer.GetProperty("total").GetInt32());
            return names;
        }

        // The library's buckets: under 10 hours, 10 to 30, over 30; none said or over 200, unknown.
        await Kept("?length=short", "Rogue Short");
        await Kept("?length=medium", "Rogue Medium", "Rogue Thirty", "Rogue Paused");
        await Kept("?length=long", "Rogue Long");
        await Kept("?length=unknown", "Rogue Endless Length", "Rogue Unknown");
        await Kept("?length=short&length=long", "Rogue Short", "Rogue Long");
        await Kept("?kind=paused", "Rogue Paused");
        await Kept("?kind=never&kind=to_play", [.. all.Where(name => name != "Rogue Paused")]);
        await Kept("?length=medium&kind=never", "Rogue Medium", "Rogue Thirty");
        await Kept("?length=short&kind=paused");

        // In parts, counted once filtered.
        var part = await NextAsync(browser, "?length=medium&offset=1&limit=1");
        Assert.Equal(3, part.GetProperty("total").GetInt32());
        Assert.Equal(all.Where(new[] { "Rogue Medium", "Rogue Thirty", "Rogue Paused" }.Contains).Skip(1).Take(1), Proposals(part).Select(Name));

        foreach (var query in new[] { "?length=huge", "?length=short&length=", "?kind=finished", "?kind=Never" })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, await browser.GetAsync("/api/v1/library/next-games" + query, TestContext.Current.CancellationToken).StatusAsync());
        }
    }

    [Fact]
    public async Task The_tags_are_read_once_in_both_shapes_as_each_alone_gives_them()
    {
        // A game two stores have: shown, its tags of both, each once at its best place; weighed, those of one
        // entry whole, the first by store. A game with none is left out of both.
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var games = await ReadAsync(app, browser);
        await browser.PutAsJsonAsync($"/api/v1/games/{games["Rogue Finished"]}/status", new { status = "finished" }, cancellationToken: TestContext.Current.CancellationToken);
        var both = games["Rogue Metro New"];
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var other = new StoreEntryRow
            {
                Id = Guid.CreateVersion7(),
                GameId = both,
                Source = "xbox",
                ExternalId = "77",
                Name = "Rogue Metro New",
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.StoreEntries.Add(other);
            db.StoreEntryTags.AddRange(
                new StoreEntryTagRow { StoreEntryId = other.Id, TagId = Horror, Weight = 90, Rank = 0 },
                new StoreEntryTagRow { StoreEntryId = other.Id, TagId = Farming, Weight = 10, Rank = 1 });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        string[] shownOfBoth = ["steam:" + Roguelike, "xbox:" + Horror, "steam:" + Metroidvania, "xbox:" + Farming];
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var catalogue = scope.ServiceProvider.GetRequiredService<ICatalogue>();
            Guid[] ids = [.. games.Values];
            var read = await catalogue.FindStoreTagsAndWeightsAsync(ids, TestContext.Current.CancellationToken);

            // Shown as the tags of a page are read alone.
            var alone = await catalogue.FindStoreTagsAsync(ids, TestContext.Current.CancellationToken);
            Assert.Equal(alone.Keys.Order(), read.Shown.Keys.Order());
            Assert.All(alone, game => Assert.Equal(game.Value, read.Shown[game.Key]));
            Assert.Equal(shownOfBoth, read.Shown[both]);

            // Weighed: one entry's tags, the first by store; a game of one store, its own.
            Assert.Equal(read.Shown.Keys.Order(), read.Weighted.Keys.Order());
            Assert.DoesNotContain(games["No Feature"], read.Weighted.Keys);
            Assert.DoesNotContain(games["World Untagged"], read.Weighted.Keys);
            Assert.Equal(
                [new WeightedStoreTag("steam:" + Roguelike, 100, 0), new WeightedStoreTag("steam:" + Metroidvania, 20, 1)],
                read.Weighted[both]);
            Assert.Equal(
                [new WeightedStoreTag("steam:" + Roguelike, 100, 0), new WeightedStoreTag("steam:" + Metroidvania, 50, 1)],
                read.Weighted[games["Rogue Finished"]]);
        }

        // The page shows the tags read with the weights.
        var shown = Proposals(await NextAsync(browser)).Single(next => Name(next) == "Rogue Metro New");
        Assert.Equal(shownOfBoth, Words(shown.GetProperty("game").GetProperty("store_tags")));
    }

    [Fact]
    public async Task A_wish_finds_the_candidates_that_answer_it_even_those_the_taste_would_not_propose()
    {
        Game[] library =
        [
            new("Rogue Played Through", 900, LongAgo, [(Roguelike, 100)], NormallyHours: 5),
            new("Horror Short", 0, null, [(Horror, 100)], NormallyHours: 4),
            new("Horror Rogue Long", 0, null, [(Horror, 100), (Roguelike, 100)], NormallyHours: 40),
            new("Horror Played Through", 900, LongAgo, [(Horror, 100)], NormallyHours: 5),
            new("Rogue New", 0, null, [(Roguelike, 100)], NormallyHours: 8),
            new("Farm New", 0, null, [(Farming, 100)]),
        ];
        await using var app = await StartAsync(library);
        using var browser = app.Browser();
        await ReadAsync(app, browser, library);
        var proposed = await NextAsync(browser);
        Assert.Equal(JsonValueKind.Null, proposed.GetProperty("wish").ValueKind);

        // Horror is played through too, so both are the taste: the game that has both answers as well and is closer.
        var answer = await NextAsync(browser, "?q=" + Uri.EscapeDataString("Un truc d'horreur, Zorglub"));
        Assert.Equal(["Horror Rogue Long", "Horror Short"], Proposals(answer).Select(Name));
        Assert.Equal(2, answer.GetProperty("total").GetInt32());
        var first = Proposals(answer)[0];
        Assert.Equal(("store_tag", "steam:" + Horror), Feature(Assert.Single(first.GetProperty("reason").GetProperty("features").EnumerateArray())));
        Assert.Equal("never", first.GetProperty("kind").GetString());

        var wish = answer.GetProperty("wish");
        var term = Assert.Single(wish.GetProperty("understood").EnumerateArray());
        Assert.Equal("horreur", term.GetProperty("words").GetString());
        Assert.Equal(("store_tag", "steam:" + Horror), Feature(Assert.Single(term.GetProperty("features").EnumerateArray())));
        Assert.Equal(JsonValueKind.Null, term.GetProperty("length").ValueKind);
        Assert.Equal(["Zorglub"], Words(wish.GetProperty("unknown")));

        // A length said keeps the games of that length, as the filter does, and both keep.
        Assert.Equal(["Horror Short"], Proposals(await NextAsync(browser, "?q=horror%20court")).Select(Name));
        Assert.Empty(Proposals(await NextAsync(browser, "?q=horror%20court&length=long")));
        var shortOnly = await NextAsync(browser, "?q=short");
        Assert.Equal(["Horror Short", "Rogue New"], Proposals(shortOnly).Select(Name).Order(StringComparer.Ordinal));
        Assert.Equal("short", shortOnly.GetProperty("wish").GetProperty("understood")[0].GetProperty("length").GetString());

        // Nothing the library has is answered by nothing; a blank wish is none.
        var racing = await NextAsync(browser, "?q=course");
        Assert.Empty(Proposals(racing));
        Assert.Empty(racing.GetProperty("wish").GetProperty("understood")[0].GetProperty("features").EnumerateArray());
        var blank = await NextAsync(browser, "?q=%20%20");
        Assert.Equal(JsonValueKind.Null, blank.GetProperty("wish").ValueKind);
        Assert.Equal(Proposals(proposed).Select(Name), Proposals(blank).Select(Name));

        Assert.Equal(
            HttpStatusCode.UnprocessableEntity,
            await browser.GetAsync("/api/v1/library/next-games?q=" + new string('a', 201), TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.OK, await browser.GetAsync("/api/v1/library/next-games?q=" + new string('a', 200), TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task The_routes_are_described()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var api = await ApiDescription.ReadAsync(browser);
        Assert.Equal(["200", "401", "422"], api.Statuses("/api/v1/library/next-games"));
        Assert.Equal(["204", "401", "403", "404"], api.Statuses("/api/v1/games/{id}/set-aside", "put"));
        Assert.Equal(["204", "401", "403", "404"], api.Statuses("/api/v1/games/{id}/set-aside", "delete"));
        Assert.Equal(["200", "401"], api.Statuses("/api/v1/library/set-aside"));
        var parameters = api.Operation("/api/v1/library/next-games").GetProperty("parameters")
            .EnumerateArray().ToDictionary(parameter => parameter.GetProperty("name").GetString() ?? "");
        Assert.Equal(["offset", "limit", "length", "kind", "q"], parameters.Keys);
        Assert.Equal(200, parameters["q"].GetProperty("schema").GetProperty("maxLength").GetInt32());
        Assert.Equal("array", parameters["length"].GetProperty("schema").GetProperty("type").GetString());
        Assert.Equal("array", parameters["kind"].GetProperty("schema").GetProperty("type").GetString());
        string[] Words(string parameter) =>
            [.. parameters[parameter].GetProperty("schema").GetProperty("items").GetProperty("enum").EnumerateArray().Select(word => word.GetString() ?? "")];
        Assert.Equal(["short", "medium", "long", "unknown"], Words("length"));
        Assert.Equal(["never", "to_play", "paused"], Words("kind"));

        Assert.Equal(["total", "offset", "limit", "set_aside", "games", "wish"], api.Fields("NextGamesResponse"));
        Assert.Equal(["understood", "unknown"], api.Fields("WishResponse"));
        Assert.Equal(["words", "features", "length"], api.Fields("WishTermResponse"));
        Assert.Equal(["kind", "key"], api.Fields("WishFeatureResponse"));
        Assert.Equal(["game", "kind", "score", "reason"], api.Fields("NextGameResponse"));
        Assert.Equal(["features", "like"], api.Fields("NextGameReasonResponse"));
        Assert.Equal(["kind", "key", "share"], api.Fields("ReasonFeatureResponse"));
        Assert.Equal(["game_id", "name", "playtime_seconds"], api.Fields("LikeGameResponse"));
        Assert.Equal(["games"], api.Fields("SetAsideResponse"));
        Assert.Equal(["game", "set_at", "until"], api.Fields("SetAsideGameResponse"));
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

    private static async Task<List<JsonElement>> SetAsideAsync(HttpClient browser) =>
        [.. (await browser.GetAsync("/api/v1/library/set-aside").JsonAsync()).GetProperty("games").EnumerateArray()];

    private static List<JsonElement> Proposals(JsonElement answer) => [.. answer.GetProperty("games").EnumerateArray()];

    private static string Name(JsonElement next) => next.GetProperty("game").GetProperty("name").GetString() ?? "";

    private static (string Kind, string Key) Feature(JsonElement feature) =>
        (feature.GetProperty("kind").GetString() ?? "", feature.GetProperty("key").GetString() ?? "");

    private static string[] Words(JsonElement array) => [.. array.EnumerateArray().Select(word => word.GetString() ?? "")];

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
