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

/// <summary>The reading of the Steam wishlists, and what the wishlist route answers. Steam answers from
/// memory, and the clock is the test's: a turn of the schedule is run by hand, as the app's timer would.</summary>
public sealed class WishlistTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_connector_reads_a_recorded_wishlist_and_names_its_games_with_no_key()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });

        var reading = await Source(app).ReadWishlistAsync(SteamId, credential: null, TestContext.Current.CancellationToken);

        Assert.Equal("wishlist", reading.Kind);
        Assert.Equal(FakeSteam.Recorded("wishlist.json"), reading.Payload);
        Assert.Equal(
            [
                ("620", "Portal 2", 1, DateTimeOffset.FromUnixTimeSeconds(1790000000)),
                ("400", "Portal", 0, DateTimeOffset.FromUnixTimeSeconds(1795000000)),
                ("70", (string?)null, 2, DateTimeOffset.FromUnixTimeSeconds(1780000000)),
            ],
            reading.Items.Select(item => (item.ExternalId, item.Name, item.Priority, item.AddedAt!.Value)).ToArray());
        var names = Assert.Single(reading.NameAnswers);
        Assert.Equal(("wishlist-names", FakeSteam.Recorded("wishlist-names.json")), (names.Kind, names.Payload));

        // Both asked of the store's client, which never carries a key; the library's client is not used.
        Assert.Equal(
            ["/IWishlistService/GetWishlist/v1/", "/IStoreBrowseService/GetItems/v1/"],
            steam.StoreRequests.Select(request => request.Address.AbsolutePath).ToArray());
        Assert.Equal($"?steamid={SteamId}", steam.StoreRequests[0].Address.Query);
        Assert.All(steam.StoreRequests, request => Assert.Null(request.Key));
        Assert.Empty(steam.Requests);

        // An owner's own key is sent when they gave one: the wishlist is asked with it.
        var own = await Source(app).ReadWishlistAsync(SteamId, FakeSteam.Key, TestContext.Current.CancellationToken);
        Assert.Equal(3, own.Items.Count);
        var (address, key) = Assert.Single(steam.Requests);
        Assert.Equal("/IWishlistService/GetWishlist/v1/", address.AbsolutePath);
        Assert.Equal(FakeSteam.Key, key);

        // An empty or private wishlist: no game, and no name asked.
        steam.Wishlist = FakeSteam.Recorded("wishlist-none.json");
        var before = steam.StoreRequests.Count;
        var none = await Source(app).ReadWishlistAsync(SteamId, null, TestContext.Current.CancellationToken);
        Assert.Empty(none.Items);
        Assert.Empty(none.NameAnswers);
        Assert.Equal(before + 1, steam.StoreRequests.Count);

        // Not an answer of Steam's: unreadable. Not a SteamID: nothing is asked.
        steam.Wishlist = "{\"nothing\":1}";
        Assert.Equal(SourceError.Unreadable, (await Assert.ThrowsAsync<SourceException>(() => Source(app).ReadWishlistAsync(SteamId, null, TestContext.Current.CancellationToken))).Error);
        before = steam.StoreRequests.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => Source(app).ReadWishlistAsync("not-a-steam-id", null, TestContext.Current.CancellationToken));
        Assert.Equal(before, steam.StoreRequests.Count);
    }

    [Fact]
    public async Task A_turn_keeps_the_wishlist_and_the_route_lists_the_ranked_games_first()
    {
        var steam = Steam();
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(
            [("Portal 2", 1), (null, 2), ("Portal", 0)],
            wishlist.GetProperty("games").EnumerateArray()
                .Select(game => (game.GetProperty("name").GetString(), game.GetProperty("priority").GetInt32()))
                .ToArray());
        Assert.Equal(Now, wishlist.GetProperty("read_at").GetDateTimeOffset());
        var games = await GamesAsync(app);
        Assert.Equal(games["620"], wishlist.GetProperty("games")[0].GetProperty("id").GetGuid());

        // The answer is the account's, kept for good; the names' are the instance's.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var kept = await db.RawSnapshots.AsNoTracking().Where(s => s.Kind.StartsWith("wishlist")).ToListAsync(TestContext.Current.CancellationToken);
            Assert.Equal(account, Assert.Single(kept, s => s.Kind == "wishlist").LinkedAccountId);
            Assert.Null(Assert.Single(kept, s => s.Kind == "wishlist-names").LinkedAccountId);
        }

        // Wished games are asked where their covers are, as owned ones are.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var due = await scope.ServiceProvider.GetRequiredService<ICatalogue>().ListCoverPathsDueAsync(account, Now, TestContext.Current.CancellationToken);
            Assert.Equal(["400", "620", "70"], due.Select(entry => entry.ExternalId).Order(StringComparer.Ordinal).ToArray());
        }
    }

    [Fact]
    public async Task A_wishlist_is_read_once_a_day_and_a_reading_replaces_the_last()
    {
        var steam = Steam();
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        await LinkAsync(app, browser);

        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));
        var asked = steam.StoreRequests.Count;

        // Read today already: not asked again before tomorrow.
        clock.Now = Now.AddHours(17);
        Assert.Equal(0, await TurnAsync<WishlistScheduler>(app));
        Assert.Equal(asked, steam.StoreRequests.Count);

        // Tomorrow, Portal 2 was bought: it left the wishlist.
        clock.Now = Now.AddDays(1);
        steam.Wishlist = "{\"response\":{\"items\":[{\"appid\":400,\"priority\":0,\"date_added\":1795000000},{\"appid\":70,\"priority\":1,\"date_added\":1780000000}]}}";
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));
        Assert.Equal(["70", "400"], await WishedAsync(app, browser));

        // Then empty, or made private: nothing is wished any more.
        clock.Now = Now.AddDays(2);
        steam.Wishlist = FakeSteam.Recorded("wishlist-none.json");
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));
        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Empty(wishlist.GetProperty("games").EnumerateArray());
        Assert.Equal(Now.AddDays(2), wishlist.GetProperty("read_at").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_store_that_fails_is_asked_again_an_hour_later_and_nothing_is_kept()
    {
        var steam = Steam();
        steam.StoreStatus = HttpStatusCode.ServiceUnavailable;
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        await LinkAsync(app, browser);

        await TurnAsync<WishlistScheduler>(app);
        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Empty(wishlist.GetProperty("games").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, wishlist.GetProperty("read_at").ValueKind);
        var asked = steam.StoreRequests.Count;

        clock.Now = Now.AddMinutes(30);
        await TurnAsync<WishlistScheduler>(app);
        Assert.Equal(asked, steam.StoreRequests.Count);

        steam.StoreStatus = HttpStatusCode.OK;
        clock.Now = Now.AddHours(1);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));
        Assert.Equal(["620", "70", "400"], await WishedAsync(app, browser));
    }

    [Fact]
    public async Task A_wishlist_whose_names_the_store_does_not_give_is_kept_without_them()
    {
        var steam = Steam();
        steam.StoreAnswerFor = (rank, _) => rank == 1 ? (HttpStatusCode.TooManyRequests, "") : null;
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        await LinkAsync(app, browser);

        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(3, wishlist.GetProperty("total").GetInt32());
        Assert.All(wishlist.GetProperty("games").EnumerateArray(), game => Assert.Equal(JsonValueKind.Null, game.GetProperty("name").ValueKind));
        Assert.Equal(Now, wishlist.GetProperty("read_at").GetDateTimeOffset());
    }

    [Fact]
    public async Task The_route_answers_the_wishlist_in_parts()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        var page = await browser.GetAsync("/api/v1/wishlist?offset=1&limit=1", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal((3, 1, 1), (page.GetProperty("total").GetInt32(), page.GetProperty("offset").GetInt32(), page.GetProperty("limit").GetInt32()));
        var games = await GamesAsync(app);
        Assert.Equal(games["70"], Assert.Single(page.GetProperty("games").EnumerateArray()).GetProperty("id").GetGuid());

        var whole = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(100, whole.GetProperty("limit").GetInt32());

        foreach (var asked in new[] { "offset=-1", "limit=0", $"limit={Limits.WishlistPage + 1}" })
        {
            Assert.Equal(
                HttpStatusCode.UnprocessableEntity,
                await browser.GetAsync($"/api/v1/wishlist?{asked}", TestContext.Current.CancellationToken).StatusAsync());
        }
    }

    [Fact]
    public async Task A_game_known_with_no_name_takes_the_stores_and_one_named_keeps_its_own()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await RecordAsync(app, account, Now.AddDays(-1), ("620", "Portal 2 (mine)", 60), ("400", null, 30));

        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        var names = await app.Services.CreateAsyncScope().ServiceProvider.GetRequiredService<ICatalogue>()
            .FindNamesAsync([.. (await GamesAsync(app)).Values], TestContext.Current.CancellationToken);
        var games = await GamesAsync(app);
        Assert.Equal("Portal 2 (mine)", names[games["620"]]);
        Assert.Equal("Portal", names[games["400"]]);
        Assert.Null(names[games["70"]]);
    }

    [Fact]
    public async Task Unlinking_an_account_takes_its_wishes_with_it_and_another_owner_sees_none()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        using var other = await OtherAccountAsync(app, withSameLibrary: false);
        Assert.Empty((await other.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("games").EnumerateArray());

        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}", TestContext.Current.CancellationToken).StatusAsync());
        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Empty(wishlist.GetProperty("games").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, wishlist.GetProperty("read_at").ValueKind);

        using var nobody = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, await nobody.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task The_wishlist_is_weighed_against_the_library_s_taste_ordered_by_it_and_searched_by_a_wish()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<SyncScheduler>(app);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        // Played: Portal 2 (a, b) and Half-Life 2 (c). Wished: Portal 2, Portal (a), and 70 (z, never played).
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var entries = await db.StoreEntries.ToDictionaryAsync(entry => entry.ExternalId, TestContext.Current.CancellationToken);
            foreach (var (id, name) in new[] { ("a", "Puzzle"), ("b", "First-Person"), ("c", "Shooter"), ("z", "Sci-fi") })
            {
                db.StoreTagNames.Add(new StoreTagNameRow { Source = "steam", TagId = id, Language = "en", Name = name, ReadAt = Now });
            }

            foreach (var (game, tags) in new[] { ("620", new[] { "a", "b" }), ("220", ["c"]), ("400", ["a"]), ("70", ["z"]) })
            {
                foreach (var (tag, rank) in tags.Select((tag, rank) => (tag, rank)))
                {
                    db.StoreEntryTags.Add(new StoreEntryTagRow { StoreEntryId = entries[game].Id, TagId = tag, Weight = 100, Rank = rank });
                }
            }

            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var games = await GamesAsync(app);
        var names = games.ToDictionary(game => game.Value, game => game.Key);
        string[] Order(JsonElement answer) => [.. answer.GetProperty("games").EnumerateArray().Select(game => names[game.GetProperty("id").GetGuid()])];

        // As the account ordered it, unless asked otherwise.
        var byOrder = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(["620", "70", "400"], Order(byOrder));
        Assert.Equal(JsonValueKind.Null, byOrder.GetProperty("wish").ValueKind);

        // The closest to the taste first; the one it shares nothing with last, with no score and no reason.
        var byFit = await browser.GetAsync("/api/v1/wishlist?sort=fit", TestContext.Current.CancellationToken).JsonAsync();
        // Portal 2 is owned and wished: without its own hours, the taste is Half-Life 2's, which shares nothing with it.
        Assert.Equal(["400", "620", "70"], Order(byFit));
        var portal = byFit.GetProperty("games")[0];
        Assert.InRange(portal.GetProperty("score").GetDouble(), 0.01, 1);
        Assert.Equal(("store_tag", "steam:a"), (portal.GetProperty("reason").GetProperty("features")[0].GetProperty("kind").GetString(), portal.GetProperty("reason").GetProperty("features")[0].GetProperty("key").GetString()));
        Assert.Equal(games["620"], portal.GetProperty("reason").GetProperty("like")[0].GetProperty("game_id").GetGuid());
        var apart = byFit.GetProperty("games")[2];
        Assert.Equal(JsonValueKind.Null, apart.GetProperty("score").ValueKind);
        Assert.Empty(apart.GetProperty("reason").GetProperty("features").EnumerateArray());

        // A game is never given as close to itself.
        Assert.DoesNotContain(
            byFit.GetProperty("games")[1].GetProperty("reason").GetProperty("like").EnumerateArray(),
            like => like.GetProperty("game_id").GetGuid() == games["620"]);

        // A wish keeps the games that answer it, whatever the order asked for, and says what it understood.
        var wished = await browser.GetAsync("/api/v1/wishlist?sort=discount&q=puzzle%20blabla", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(["400", "620"], Order(wished).Order(StringComparer.Ordinal));
        Assert.Equal((2, 3), (wished.GetProperty("total").GetInt32(), wished.GetProperty("wished").GetInt32()));
        Assert.Equal("puzzle", wished.GetProperty("wish").GetProperty("understood")[0].GetProperty("words").GetString());
        Assert.Equal(["blabla"], wished.GetProperty("wish").GetProperty("unknown").EnumerateArray().Select(word => word.GetString()));

        // What the library never played can still be asked for: 70 alone is made of it.
        var never = await browser.GetAsync("/api/v1/wishlist?q=sci-fi", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(["70"], Order(never));

        foreach (var asked in new[] { "sort=price", "q=" + new string('a', Wishes.MostCharacters + 1) })
        {
            var refused = await browser.GetAsync("/api/v1/wishlist?" + asked, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        }
    }

    [Fact]
    public async Task A_wished_game_says_how_long_it_takes_and_which_games_never_launched_are_close_to_it()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<SyncScheduler>(app);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        // Of the same tags: 70, wished alone, Portal, owned and never launched, and Half-Life 2, played.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var entries = await db.StoreEntries.ToDictionaryAsync(entry => entry.ExternalId, TestContext.Current.CancellationToken);
            string[] made = ["a", "b", "c", "d", "e"];
            foreach (var (game, tags) in new[] { ("70", made), ("400", made), ("220", made), ("620", ["z"]) })
            {
                foreach (var (tag, rank) in tags.Select((tag, rank) => (tag, rank)))
                {
                    db.StoreEntryTags.Add(new StoreEntryTagRow { StoreEntryId = entries[game].Id, TagId = tag, Weight = 100, Rank = rank });
                }
            }

            foreach (var (game, igdb, hours) in new[] { ("70", 5070, 12), ("400", 5400, 3) })
            {
                db.IgdbGames.Add(new IgdbGameRow { IgdbId = igdb, Name = game, NormallySeconds = hours * 3600, ReadAt = Now });
                entries[game].IgdbId = igdb;
            }

            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var games = await GamesAsync(app);
        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        JsonElement Wished(string id) => wishlist.GetProperty("games").EnumerateArray().Single(game => game.GetProperty("id").GetGuid() == games[id]);

        Assert.Equal(12 * 3600, Wished("70").GetProperty("normally_seconds").GetInt32());
        var unplayed = Assert.Single(Wished("70").GetProperty("unplayed").EnumerateArray());
        Assert.Equal(
            (games["400"], "Portal", 3 * 3600),
            (unplayed.GetProperty("game_id").GetGuid(), unplayed.GetProperty("name").GetString(), unplayed.GetProperty("normally_seconds").GetInt32()));

        // Nobody said how long Portal 2 takes, and nothing unplayed is close to it; Portal is not close to itself.
        Assert.Equal(JsonValueKind.Null, Wished("620").GetProperty("normally_seconds").ValueKind);
        Assert.Empty(Wished("620").GetProperty("unplayed").EnumerateArray());
        Assert.Empty(Wished("400").GetProperty("unplayed").EnumerateArray());
    }

    [Fact]
    public async Task Whether_a_game_runs_on_SteamOS_is_said_in_the_wishlist_and_on_its_page()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var entries = await db.StoreEntries.ToDictionaryAsync(entry => entry.ExternalId, TestContext.Current.CancellationToken);
            entries["70"].SteamOs = SteamOsWords.Unsupported;
            entries["400"].SteamOs = SteamOsWords.Compatible;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var games = await GamesAsync(app);
        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        foreach (var (id, said) in new[] { ("70", "unsupported"), ("400", "compatible"), ("620", null) })
        {
            var wished = wishlist.GetProperty("games").EnumerateArray().Single(game => game.GetProperty("id").GetGuid() == games[id]);
            Assert.Equal(said, wished.GetProperty("steam_os").GetString());
            var page = await browser.GetAsync($"/api/v1/games/{games[id]}", TestContext.Current.CancellationToken).JsonAsync();
            Assert.Equal(said, Assert.Single(page.GetProperty("stores").EnumerateArray()).GetProperty("steam_os").GetString());
        }
    }

    [Fact]
    public async Task A_game_two_entries_of_a_store_rated_says_the_same_in_the_wishlist_and_first_on_its_page()
    {
        var steam = Steam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));
        var game = (await GamesAsync(app))["70"];
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            (await db.StoreEntries.SingleAsync(entry => entry.ExternalId == "70", TestContext.Current.CancellationToken)).SteamOs = SteamOsWords.Unsupported;

            // Made after "70" and sorted before it: the order of the entries' ids is not the page's.
            db.StoreEntries.Add(new StoreEntryRow { Id = Guid.CreateVersion7(), GameId = game, Source = "steam", ExternalId = "1000", SteamOs = SteamOsWords.Compatible, CreatedAt = Now });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        var wished = wishlist.GetProperty("games").EnumerateArray().Single(each => each.GetProperty("id").GetGuid() == game);
        Assert.Equal("compatible", wished.GetProperty("steam_os").GetString());
        var page = await browser.GetAsync($"/api/v1/games/{game}", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(
            [("1000", "compatible"), ("70", "unsupported")],
            page.GetProperty("stores").EnumerateArray().Select(store => (store.GetProperty("external_id").GetString(), store.GetProperty("steam_os").GetString())));
    }

    /// <summary>A fake Steam whose store answers the wishlist and its names from the recorded answers.</summary>
    private static FakeSteam Steam() => new();

    private static async Task<string[]> WishedAsync(TestApp app, HttpClient browser)
    {
        var games = (await GamesAsync(app)).ToDictionary(game => game.Value, game => game.Key);
        return
        [
            .. (await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync())
                .GetProperty("games").EnumerateArray()
                .Select(game => games[game.GetProperty("id").GetGuid()]),
        ];
    }

    private static Task<TestApp> StartAsync(FakeSteam steam, TestClock clock) =>
        steam.StartAppAsync(services: services => services.AddSingleton<TimeProvider>(clock));

    private static IWishlistSource Source(TestApp app) => app.Services.GetRequiredService<IWishlistSource>();
}
