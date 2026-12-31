using System.Globalization;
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

/// <summary>The reading of the wished games' prices, per country, and what the wishlist says of them. Steam
/// answers from memory, and the clock is the test's: a turn of each schedule is run by hand.</summary>
public sealed class PriceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 6, 0, 0, TimeSpan.Zero);

    /// <summary>When the recorded discount ends: 4 January 2027, 18:00 UTC.</summary>
    private static readonly DateTimeOffset DiscountEnds = DateTimeOffset.FromUnixTimeSeconds(1799085600);

    private const string OnlyPortal2 = "{\"response\":{\"items\":[{\"appid\":620,\"priority\":1,\"date_added\":1790000000}]}}";

    [Fact]
    public async Task The_connector_reads_recorded_prices_and_their_currency_with_no_key()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now });

        var reading = await Source(app).ReadPricesAsync("FR", ["620", "400", "70"], null, TestContext.Current.CancellationToken);

        // Portal 2 sold alone, not in the cheaper-looking bundle; the discount's end and the lowest of 30 days.
        Assert.Equal(
            new PriceItem(new StorePrice("EUR", 204, 819, 75, DiscountEnds, 204), false, 98, 412000),
            reading.Items["620"]);
        Assert.Equal(new PriceItem(new StorePrice("EUR", 819, 819, 0, null, 204), false, 97, 120000), reading.Items["400"]);
        Assert.Equal(new PriceItem(null, false, null, null), reading.Items["70"]);
        Assert.Equal(
            [("prices", FakeSteam.Recorded("prices.json")), ("price-currency", FakeSteam.Recorded("price-currency.json"))],
            reading.Answers.Select(answer => (answer.Kind, answer.Payload)).ToArray());

        Assert.Equal(2, steam.StoreRequests.Count);
        Assert.Contains("\"country_code\":\"FR\"", Uri.UnescapeDataString(steam.StoreRequests[0].Address.Query), StringComparison.Ordinal);
        Assert.Equal("https://store.steampowered.com/api/appdetails?appids=620,400&cc=fr&filters=price_overview", steam.StoreRequests[1].Address.AbsoluteUri);
        Assert.All(steam.StoreRequests, request => Assert.Null(request.Key));
        Assert.Empty(steam.Requests);

        // A free game is free, with no price, and no currency is asked when nothing has a price.
        steam.Prices = "{\"response\":{\"store_items\":[{\"id\":440,\"success\":1,\"is_free\":true}]}}";
        var free = await Source(app).ReadPricesAsync("FR", ["440"], null, TestContext.Current.CancellationToken);
        Assert.Equal(new PriceItem(null, true, null, null), free.Items["440"]);
        Assert.Single(free.Answers);
        Assert.Equal(3, steam.StoreRequests.Count);
        steam.Prices = FakeSteam.Recorded("prices.json");

        // A currency an earlier reading of the turn gave is not asked again.
        var known = await Source(app).ReadPricesAsync("FR", ["620"], "EUR", TestContext.Current.CancellationToken);
        Assert.Equal("EUR", known.Items["620"].Price?.Currency);
        Assert.Equal("EUR", known.Currency);
        Assert.Single(known.Answers);
        Assert.Equal(4, steam.StoreRequests.Count);

        // Details that name no price for the first game: the next one's currency is taken.
        steam.PriceCurrency = "{\"620\":{\"success\":true,\"data\":[]},\"400\":{\"success\":true,\"data\":{\"price_overview\":{\"currency\":\"EUR\"}}}}";
        var second = await Source(app).ReadPricesAsync("FR", ["620", "400"], null, TestContext.Current.CancellationToken);
        Assert.Equal(["EUR", "EUR"], second.Items.Values.Select(item => item.Price?.Currency));

        // A game the store could not answer about is left out, not taken as one it does not sell.
        steam.Prices = "{\"response\":{\"store_items\":[{\"id\":620,\"success\":2},{\"id\":70,\"success\":15}]}}";
        var failed = await Source(app).ReadPricesAsync("FR", ["620", "70"], null, TestContext.Current.CancellationToken);
        Assert.Equal(["70"], failed.Items.Keys);
        steam.Prices = FakeSteam.Recorded("prices.json");

        // A currency the details do not name: unreadable. Not a country: nothing is asked.
        steam.PriceCurrency = "{\"620\":{\"success\":false}}";
        Assert.Equal(
            SourceError.Unreadable,
            (await Assert.ThrowsAsync<SourceException>(() => Source(app).ReadPricesAsync("FR", ["620"], null, TestContext.Current.CancellationToken))).Error);
        var before = steam.StoreRequests.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => Source(app).ReadPricesAsync("fr", ["620"], null, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => Source(app).ReadPricesAsync("XX", ["620"], null, TestContext.Current.CancellationToken));
        Assert.Equal(before, steam.StoreRequests.Count);
    }

    [Fact]
    public async Task The_wishlist_shows_the_prices_of_the_accounts_country_and_the_instances_until_it_chooses()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now }, country: "DE");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));

        Assert.Equal(
            ("DE", false),
            await browser.GetAsync("/api/v1/library/store-country", TestContext.Current.CancellationToken).JsonAsync() is var chosen
                ? (chosen.GetProperty("country").GetString(), chosen.GetProperty("chosen").GetBoolean())
                : default);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        Assert.Contains("\"country_code\":\"DE\"", Uri.UnescapeDataString(PriceRequests(steam).Last().Query), StringComparison.Ordinal);

        var wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal("DE", wishlist.GetProperty("country").GetString());
        var portal2 = Game(wishlist, "Portal 2").GetProperty("price");
        Assert.Equal("EUR", portal2.GetProperty("currency").GetString());
        Assert.Equal(204, portal2.GetProperty("final_cents").GetInt64());
        Assert.Equal(819, portal2.GetProperty("original_cents").GetInt64());
        Assert.Equal(75, portal2.GetProperty("discount_percent").GetInt32());
        Assert.Equal(DiscountEnds, portal2.GetProperty("discount_ends_at").GetDateTimeOffset());
        Assert.Equal(204, portal2.GetProperty("lowest_recent_cents").GetInt64());
        Assert.Equal(204, portal2.GetProperty("lowest_seen_cents").GetInt64());
        Assert.Equal(Now, portal2.GetProperty("since").GetDateTimeOffset());
        Assert.Equal(98, portal2.GetProperty("review_percent").GetInt32());
        var unknown = wishlist.GetProperty("games").EnumerateArray().Single(game => game.GetProperty("name").ValueKind == JsonValueKind.Null);
        Assert.Equal(JsonValueKind.Null, unknown.GetProperty("price").GetProperty("currency").ValueKind);
        Assert.False(unknown.GetProperty("price").GetProperty("free").GetBoolean());

        // Read today already: nothing is due before tomorrow.
        Assert.Equal(0, await TurnAsync<PriceScheduler>(app));

        // The account chooses France: its games are due there, and the wishlist waits for them.
        var set = await browser.PutAsJsonAsync("/api/v1/library/store-country", new { country = "fr" }, TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(("FR", true), (set.GetProperty("country").GetString(), set.GetProperty("chosen").GetBoolean()));
        wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal("FR", wishlist.GetProperty("country").GetString());
        Assert.All(wishlist.GetProperty("games").EnumerateArray(), game => Assert.Equal(JsonValueKind.Null, game.GetProperty("price").ValueKind));
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        Assert.Contains("\"country_code\":\"FR\"", Uri.UnescapeDataString(PriceRequests(steam).Last().Query), StringComparison.Ordinal);
        wishlist = await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(204, Game(wishlist, "Portal 2").GetProperty("price").GetProperty("final_cents").GetInt64());

        Assert.Equal(
            (HttpStatusCode.UnprocessableEntity, "unknown_country"),
            await browser.PutAsJsonAsync("/api/v1/library/store-country", new { country = "XX" }, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.UnprocessableEntity, "invalid_request"),
            await browser.PutAsJsonAsync("/api/v1/library/store-country", new { country = "FRA" }, TestContext.Current.CancellationToken).RefusalAsync());
        using var nobody = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, await nobody.GetAsync("/api/v1/library/store-country", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task A_game_s_prices_are_answered_in_the_account_s_country_the_earliest_first()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam, new TestClock { Now = Now }, country: "DE");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        Assert.Equal(1, await TurnAsync<WishlistScheduler>(app));
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        var games = await GamesAsync(app);

        var history = await browser.GetAsync($"/api/v1/games/{games["620"]}/prices", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal("DE", history.GetProperty("country").GetString());
        var period = Assert.Single(history.GetProperty("periods").EnumerateArray());
        Assert.Equal(("EUR", 204L, 819L, 75), (period.GetProperty("currency").GetString(), period.GetProperty("final_cents").GetInt64(), period.GetProperty("original_cents").GetInt64(), period.GetProperty("discount_percent").GetInt32()));
        Assert.Equal(Now, period.GetProperty("started_at").GetDateTimeOffset());
        Assert.Equal(Now, period.GetProperty("last_seen_at").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, period.GetProperty("ended_at").ValueKind);

        // A game never read with a price, and a game the catalogue does not know, have none.
        foreach (var game in new[] { games["70"], Guid.NewGuid() })
        {
            var none = await browser.GetAsync($"/api/v1/games/{game}/prices", TestContext.Current.CancellationToken).JsonAsync();
            Assert.Empty(none.GetProperty("periods").EnumerateArray());
        }
    }

    [Fact]
    public async Task A_game_no_longer_sold_keeps_the_prices_it_had()
    {
        var steam = new FakeSteam { Prices = Portal2(499, 1999, 75, null) };
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock);
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<WishlistScheduler>(app);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        clock.Now = Now.AddDays(1);
        steam.Prices = "{\"response\":{\"store_items\":[{\"id\":620,\"success\":1,\"name\":\"Portal 2\",\"purchase_options\":[]}]}}";
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        var game = (await GamesAsync(app))["620"];
        var history = await browser.GetAsync($"/api/v1/games/{game}/prices", TestContext.Current.CancellationToken).JsonAsync();
        var period = Assert.Single(history.GetProperty("periods").EnumerateArray());
        Assert.Equal(499, period.GetProperty("final_cents").GetInt64());
        Assert.Equal(Now.AddDays(1), period.GetProperty("ended_at").GetDateTimeOffset());
    }

    [Fact]
    public async Task Only_changes_are_kept_and_the_end_of_a_discount_is_read_again_the_same_day()
    {
        var steam = new FakeSteam { Wishlist = OnlyPortal2 };
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock, country: "FR");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<WishlistScheduler>(app);

        steam.Prices = Portal2(1999, 1999, 0, null);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        // Tomorrow, a discount until the day after, read twice: one period for it.
        var ends = Now.AddDays(2).AddHours(12);
        clock.Now = Now.AddDays(1);
        steam.Prices = Portal2(499, 1999, 75, ends);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        clock.Now = Now.AddDays(2);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        // Once it ended it is due again the same day, and the full price is back.
        clock.Now = ends.AddMinutes(5);
        steam.Prices = Portal2(1999, 1999, 0, null);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        Assert.Equal(0, await TurnAsync<PriceScheduler>(app));

        var price = Game(await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync(), "Portal 2").GetProperty("price");
        Assert.Equal(1999, price.GetProperty("final_cents").GetInt64());
        Assert.Equal(499, price.GetProperty("lowest_seen_cents").GetInt64());
        Assert.Equal(Now.AddDays(2), price.GetProperty("lowest_seen_at").GetDateTimeOffset());
        Assert.Equal(ends.AddMinutes(5), price.GetProperty("since").GetDateTimeOffset());

        await using var scope = app.Services.CreateAsyncScope();
        var periods = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().PricePeriods.AsNoTracking()
            .OrderBy(period => period.StartedAt)
            .Select(period => new { period.Final, period.StartedAt, period.EndedAt })
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(
            [(1999L, Now, (DateTimeOffset?)Now.AddDays(1)), (499L, Now.AddDays(1), ends.AddMinutes(5)), (1999L, ends.AddMinutes(5), null)],
            periods.Select(period => (period.Final, period.StartedAt, period.EndedAt)).ToArray());
    }

    [Fact]
    public async Task A_discount_the_store_still_gives_once_it_ended_is_asked_again_every_hour()
    {
        var steam = new FakeSteam { Wishlist = OnlyPortal2 };
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock, country: "FR");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<WishlistScheduler>(app);
        var ends = Now.AddHours(6);
        steam.Prices = Portal2(499, 1999, 75, ends);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        clock.Now = ends.AddSeconds(20);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        clock.Now = ends.AddMinutes(30);
        Assert.Equal(0, await TurnAsync<PriceScheduler>(app));

        clock.Now = ends.AddMinutes(75);
        steam.Prices = Portal2(1999, 1999, 0, null);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        Assert.Equal(1999, (await Portal2PriceAsync(browser)).GetProperty("final_cents").GetInt64());
        clock.Now = ends.AddHours(3);
        Assert.Equal(0, await TurnAsync<PriceScheduler>(app));
    }

    [Fact]
    public async Task The_lowest_seen_is_dated_by_the_last_reading_that_found_it_whatever_the_gap_after()
    {
        var steam = new FakeSteam { Wishlist = OnlyPortal2 };
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock, country: "FR");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<WishlistScheduler>(app);
        steam.Prices = Portal2(499, 1999, 75, null);
        await TurnAsync<PriceScheduler>(app);

        clock.Now = Now.AddDays(1);
        steam.Wishlist = FakeSteam.Recorded("wishlist-none.json");
        await TurnAsync<WishlistScheduler>(app);

        clock.Now = Now.AddDays(20);
        steam.Wishlist = OnlyPortal2;
        await TurnAsync<WishlistScheduler>(app);
        steam.Prices = Portal2(1999, 1999, 0, null);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        var price = await Portal2PriceAsync(browser);
        Assert.Equal(499, price.GetProperty("lowest_seen_cents").GetInt64());
        Assert.Equal(Now, price.GetProperty("lowest_seen_at").GetDateTimeOffset());
        Assert.Equal(Now.AddDays(20), price.GetProperty("since").GetDateTimeOffset());
    }

    [Fact]
    public async Task Games_the_store_leaves_out_keep_their_price_and_do_not_hold_back_the_others()
    {
        // One more than a turn asks about, and an answer that names none of them.
        int[] games = [.. Enumerable.Range(1, PriceSchedule.EntriesPerTurn + 1).Select(n => n * 10)];
        var steam = new FakeSteam
        {
            Wishlist = "{\"response\":{\"items\":[" + string.Join(',', games.Select(id => $"{{\"appid\":{id},\"priority\":0}}")) + "]}}",
            Prices = "{\"response\":{}}",
        };
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock, country: "FR");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<WishlistScheduler>(app);

        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        Assert.Equal(4, PriceRequests(steam).Count);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        Assert.Equal(5, PriceRequests(steam).Count);
        Assert.Equal(0, await TurnAsync<PriceScheduler>(app));
        var wishlist = await browser.GetAsync("/api/v1/wishlist?limit=500", TestContext.Current.CancellationToken).JsonAsync();
        Assert.All(wishlist.GetProperty("games").EnumerateArray(), game => Assert.Equal(JsonValueKind.Null, game.GetProperty("price").ValueKind));

        // Named an hour later, then left out the day after: the price it had stays.
        clock.Now = Now.AddHours(1);
        steam.Prices = Portal2(1999, 1999, 0, null);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));
        await TurnAsync<PriceScheduler>(app);
        clock.Now = Now.AddDays(1);
        steam.Prices = "{\"response\":{}}";
        await TurnAsync<PriceScheduler>(app);
        await TurnAsync<PriceScheduler>(app);
        wishlist = await browser.GetAsync("/api/v1/wishlist?limit=500", TestContext.Current.CancellationToken).JsonAsync();
        var kept = Assert.Single(wishlist.GetProperty("games").EnumerateArray(), game => game.GetProperty("price").ValueKind != JsonValueKind.Null).GetProperty("price");
        Assert.Equal(1999, kept.GetProperty("final_cents").GetInt64());
        Assert.Equal(Now.AddHours(1), kept.GetProperty("read_at").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_store_that_fails_is_asked_again_an_hour_later_and_a_game_no_longer_wished_is_not_asked()
    {
        var steam = new FakeSteam();
        var clock = new TestClock { Now = Now };
        await using var app = await StartAsync(steam, clock, country: "FR");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<WishlistScheduler>(app);

        steam.PriceCurrency = "not json";
        await TurnAsync<PriceScheduler>(app);
        var asked = PriceRequests(steam).Count;
        clock.Now = Now.AddMinutes(30);
        await TurnAsync<PriceScheduler>(app);
        Assert.Equal(asked, PriceRequests(steam).Count);

        steam.PriceCurrency = FakeSteam.Recorded("price-currency.json");
        clock.Now = Now.AddHours(1);
        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        // Tomorrow the wishlist is empty: no price is asked any more.
        clock.Now = Now.AddDays(1);
        steam.Wishlist = FakeSteam.Recorded("wishlist-none.json");
        await TurnAsync<WishlistScheduler>(app);
        asked = PriceRequests(steam).Count;
        Assert.Equal(0, await TurnAsync<PriceScheduler>(app));
        Assert.Equal(asked, PriceRequests(steam).Count);
    }

    [Fact]
    public async Task A_turn_of_several_requests_asks_the_currency_once()
    {
        int[] games = [.. Enumerable.Range(1, 60).Select(n => n * 10)];
        var steam = new FakeSteam
        {
            Wishlist = "{\"response\":{\"items\":[" + string.Join(',', games.Select(id => $"{{\"appid\":{id},\"priority\":0}}")) + "]}}",
            Prices = "{\"response\":{\"store_items\":[" + string.Join(',', games.Select(id => $"{{\"id\":{id},\"success\":1,\"purchase_options\":[{{\"final_price_in_cents\":\"999\",\"included_game_count\":1}}]}}")) + "]}}",
            PriceCurrency = "{" + string.Join(',', games.Select(id => $"\"{id}\":{{\"success\":true,\"data\":{{\"price_overview\":{{\"currency\":\"EUR\"}}}}}}")) + "}",
        };
        await using var app = await StartAsync(steam, new TestClock { Now = Now }, country: "FR");
        using var browser = app.Browser();
        await LinkAsync(app, browser);
        await TurnAsync<WishlistScheduler>(app);

        Assert.Equal(1, await TurnAsync<PriceScheduler>(app));

        Assert.Equal(2, PriceRequests(steam).Count);
        Assert.Single(steam.StoreRequests, request => request.Address.AbsolutePath.StartsWith("/api/appdetails", StringComparison.Ordinal));
        var wishlist = await browser.GetAsync("/api/v1/wishlist?limit=100", TestContext.Current.CancellationToken).JsonAsync();
        Assert.All(wishlist.GetProperty("games").EnumerateArray(), game => Assert.Equal("EUR", game.GetProperty("price").GetProperty("currency").GetString()));
    }

    private static string Portal2(long final, long original, int discount, DateTimeOffset? endsAt)
    {
        var ends = endsAt is { } end
            ? string.Create(CultureInfo.InvariantCulture, $",\"active_discounts\":[{{\"discount_end_date\":{end.ToUnixTimeSeconds()}}}]")
            : "";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"response\":{{\"store_items\":[{{\"id\":620,\"success\":1,\"name\":\"Portal 2\",\"purchase_options\":[{{\"final_price_in_cents\":\"{final}\",\"original_price_in_cents\":\"{original}\",\"discount_pct\":{discount},\"included_game_count\":1{ends}}}]}}]}}}}");
    }

    private static async Task<JsonElement> Portal2PriceAsync(HttpClient browser) =>
        Game(await browser.GetAsync("/api/v1/wishlist", TestContext.Current.CancellationToken).JsonAsync(), "Portal 2").GetProperty("price");

    private static JsonElement Game(JsonElement wishlist, string name) =>
        wishlist.GetProperty("games").EnumerateArray().Single(game => game.GetProperty("name").GetString() == name);

    [Fact]
    public async Task A_wishlist_read_after_a_reading_made_on_request_wakes_the_price_schedule()
    {
        var steam = new FakeSteam();
        await using var app = await steam.StartAppAsync(services: services =>
        {
            services.AddSingleton<TimeProvider>(new TestClock { Now = Now });
            NoWake.Heard(services);
        });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        Assert.Equal(HttpStatusCode.OK, await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null, TestContext.Current.CancellationToken).StatusAsync());

        // No turn is run by hand, and the clock stands still: the prices are asked because the reading
        // woke the wishlist's schedule, and the wishlist it read woke theirs.
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (PriceRequests(steam).Count == 0)
        {
            Assert.True(DateTime.UtcNow < until, "the wished games' prices were not asked within thirty seconds");
            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }
    }

    private static List<Uri> PriceRequests(FakeSteam steam) =>
        [.. steam.StoreRequests.Select(request => request.Address).Where(address => Uri.UnescapeDataString(address.Query).Contains("include_all_purchase_options", StringComparison.Ordinal))];

    private static Task<TestApp> StartAsync(FakeSteam steam, TestClock clock, string? country = null) =>
        steam.StartAppAsync(
            settings: country is null ? null : new Dictionary<string, string?> { ["RESPAWN_STORE_COUNTRY"] = country },
            services: services => services.AddSingleton<TimeProvider>(clock));

    private static IPriceSource Source(TestApp app) => app.Services.GetRequiredService<IPriceSource>();
}
