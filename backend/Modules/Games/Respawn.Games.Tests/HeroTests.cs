using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>A game's wide image, across the top of its page: Steam's library hero where Steam's store
/// says one is, IGDB's first artwork when Steam has none; kept under <c>images/hero/</c> on an instance
/// that keeps images, as the covers are. Steam and IGDB answer from memory.</summary>
public sealed class HeroTests : IDisposable
{
    private const string KeptAWeek = "max-age=604800, private";

    /// <summary>Another image: IGDB's.</summary>
    private static readonly byte[] IgdbJpeg = [.. Jpeg, 7];

    private readonly string _data = Directory.CreateTempSubdirectory("respawn-data-").FullName;

    public void Dispose() => Directory.Delete(_data, recursive: true);

    [Fact]
    public async Task Steams_store_says_where_the_hero_is_with_the_cover()
    {
        var (steam, igdb, clock) = (new FakeSteam(), new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(steam, igdb, clock);
        using var browser = app.Browser();
        await ReadAllAsync(app, browser);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var heroes = await db.StoreEntries.AsNoTracking().OrderBy(e => e.ExternalId).Select(e => new { e.ExternalId, e.HeroPath }).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            [
                ("220", "33445566778899aabbccddeeff00112233445566/library_hero.jpg"),
                ("3999990", null),
                ("400", null),
                ("620", "library_hero.jpg"),
            ],
            heroes.Select(e => (e.ExternalId, e.HeroPath)));
    }

    [Fact]
    public async Task A_game_shows_steams_library_hero_and_igdbs_artwork_only_when_steam_has_none()
    {
        var (steam, igdb, clock) = (new FakeSteam(), new FakeIgdb(), new TestClock());
        steam.Images["620/library_hero.jpg"] = new(Jpeg);
        igdb.Images["t_1080p/ar0fake72a.jpg"] = new(IgdbJpeg);
        igdb.Images["t_1080p/ar0fake71.jpg"] = new(IgdbJpeg);
        await using var app = await StartAsync(steam, igdb, clock);
        using var browser = app.Browser();
        var games = await ReadAllAsync(app, browser);

        // The game says whether it has one: Steam said where Half-Life 2's is, IGDB has Portal's, and
        // nobody has one for the game neither knows.
        Assert.Equal(
            [("", false), ("Half-Life 2", true), ("Portal", true), ("Portal 2", true)],
            await Task.WhenAll(games.OrderBy(game => game.Key, StringComparer.Ordinal).Select(async game =>
                (game.Key, (await browser.GetAsync($"/api/v1/games/{game.Value}").JsonAsync()).GetProperty("has_hero").GetBoolean()))));

        // Steam has Portal 2's: kept a week by the browser and as a file of its own, IGDB's never asked for.
        using (var hero = await browser.GetAsync($"/api/v1/games/{games["Portal 2"]}/hero", TestContext.Current.CancellationToken))
        {
            Assert.Equal(Jpeg, await hero.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
            Assert.Equal(KeptAWeek, hero.Headers.CacheControl?.ToString());
            Assert.Equal($"\"steam-620-{Hash(Jpeg)}\"", hero.Headers.ETag?.Tag);
        }

        Assert.Contains($"hero/steam/620-{Hash(Jpeg)}.jpg", Files());
        Assert.Empty(igdb.ImageRequests);

        // Steam names none for Portal: IGDB's first artwork, in the width of a page.
        using (var hero = await browser.GetAsync($"/api/v1/games/{games["Portal"]}/hero", TestContext.Current.CancellationToken))
        {
            Assert.Equal(IgdbJpeg, await hero.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
            Assert.Equal($"\"igdb-ar0fake71-{Hash(IgdbJpeg)}\"", hero.Headers.ETag?.Tag);
        }

        Assert.Equal(["t_1080p/ar0fake71.jpg"], igdb.ImageRequests.Select(request => request.Path));
        Assert.Contains($"hero/igdb/ar0fake71-{Hash(IgdbJpeg)}.jpg", Files());

        // From the files afterwards, and apart from the covers.
        using (var again = await browser.GetAsync($"/api/v1/games/{games["Portal 2"]}/hero", TestContext.Current.CancellationToken))
        {
            Assert.Equal(Jpeg, await again.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        }

        Assert.Single(steam.ImageRequests, request => request.Path == "620/library_hero.jpg");
        Assert.DoesNotContain(Files(), file => file.StartsWith("cover/", StringComparison.Ordinal));

        // A store that stops saying where its hero is leaves the kept one the game's, and the game
        // still says it has one.
        await UpdateAsync(app, db => db.StoreEntries.Where(e => e.ExternalId == "620")
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.HeroPath, (string?)null)));
        Assert.True(await HasHeroAsync(browser, games["Portal 2"]));

        // Nothing where Steam said Half-Life 2's is, and no artwork: none, which the browser keeps an hour.
        using var none = await browser.GetAsync($"/api/v1/games/{games["Half-Life 2"]}/hero", TestContext.Current.CancellationToken);
        Assert.Equal("max-age=3600, private", none.Headers.CacheControl?.ToString());
        Assert.Equal((HttpStatusCode.NotFound, "no_hero"), await Task.FromResult(none).RefusalAsync());

        // And from then on the game says it has none: the place Steam said is forgotten until it is
        // asked again.
        Assert.False(await HasHeroAsync(browser, games["Half-Life 2"]));
    }

    [Fact]
    public async Task An_artwork_its_image_host_does_not_have_is_forgotten()
    {
        var (steam, igdb, clock) = (new FakeSteam(), new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(steam, igdb, clock);
        using var browser = app.Browser();
        var games = await ReadAllAsync(app, browser);
        Assert.True(await HasHeroAsync(browser, games["Portal"]));

        // Steam names none for Portal, and IGDB's host has nothing for its artwork.
        Assert.Equal(
            (HttpStatusCode.NotFound, "no_hero"),
            await browser.GetAsync($"/api/v1/games/{games["Portal"]}/hero", TestContext.Current.CancellationToken).RefusalAsync());

        Assert.False(await HasHeroAsync(browser, games["Portal"]));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Null((await db.IgdbGames.AsNoTracking().SingleAsync(g => g.IgdbId == 71, cancellationToken: TestContext.Current.CancellationToken)).ArtworkImageId);
    }

    [Fact]
    public async Task The_entries_asked_before_the_heroes_were_are_asked_for_them_alone()
    {
        var (steam, igdb, clock) = (new FakeSteam(), new FakeIgdb(), new TestClock());
        steam.Images["620/library_hero.jpg"] = new(Jpeg);
        igdb.Images["t_1080p/ar0fake71.jpg"] = new(IgdbJpeg);
        await using var app = await StartAsync(steam, igdb, clock);
        using var browser = app.Browser();
        var games = await ReadAllAsync(app, browser);

        // As the instance was before it asked for the heroes: the covers' places asked, not the heroes'.
        var coversAskedAt = clock.Now;
        await UpdateAsync(app, db => db.StoreEntries.ExecuteUpdateAsync(set => set
            .SetProperty(e => e.HeroPath, (string?)null)
            .SetProperty(e => e.HeroAskedAt, (DateTimeOffset?)null)));

        // While Steam was not asked, IGDB's artwork is passed on, and neither kept nor settled: Steam
        // may have its own.
        using (var hero = await browser.GetAsync($"/api/v1/games/{games["Portal"]}/hero", TestContext.Current.CancellationToken))
        {
            Assert.Equal(IgdbJpeg, await hero.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
            Assert.Equal("max-age=3600, private", hero.Headers.CacheControl?.ToString());
        }

        Assert.DoesNotContain(Files(), file => file.StartsWith("hero/", StringComparison.Ordinal));

        // The store is asked again for the heroes alone: the covers' places and their moment stay as
        // they were, and the covers kept on its word with them.
        clock.Advance(CoverSchedule.RetryAfter + TimeSpan.FromMinutes(1));
        await TurnAsync<CoverScheduler>(app);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var entries = await db.StoreEntries.AsNoTracking().OrderBy(e => e.ExternalId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(
            [("220", true), ("3999990", false), ("400", false), ("620", true)],
            entries.Select(e => (e.ExternalId, e.HeroPath is not null)));
        Assert.All(entries, entry => Assert.Equal((coversAskedAt, clock.Now), (entry.CoverAskedAt!.Value, entry.HeroAskedAt!.Value)));

        // Portal 2's hero is now Steam's, settled and kept.
        using var steams = await browser.GetAsync($"/api/v1/games/{games["Portal 2"]}/hero", TestContext.Current.CancellationToken);
        Assert.Equal(Jpeg, await steams.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Equal(KeptAWeek, steams.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task The_games_igdb_read_before_it_was_asked_for_artworks_have_no_settled_hero()
    {
        var (steam, igdb, clock) = (new FakeSteam(), new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(steam, igdb, clock);
        using var browser = app.Browser();
        var games = await ReadAllAsync(app, browser);

        // Portal as IGDB read it before: no artwork said, which says nothing yet.
        await UpdateAsync(app, db => db.IgdbGames.Where(g => g.IgdbId == 71).ExecuteUpdateAsync(set => set
            .SetProperty(g => g.ArtworkImageId, (string?)null)
            .SetProperty(g => g.ArtworksRead, false)));

        using var none = await browser.GetAsync($"/api/v1/games/{games["Portal"]}/hero", TestContext.Current.CancellationToken);
        Assert.Equal("no-store", none.Headers.CacheControl?.ToString());
        Assert.Equal((HttpStatusCode.NotFound, "no_hero"), await Task.FromResult(none).RefusalAsync());
    }

    private static async Task<bool> HasHeroAsync(HttpClient browser, Guid gameId) =>
        (await browser.GetAsync($"/api/v1/games/{gameId}").JsonAsync()).GetProperty("has_hero").GetBoolean();

    private static async Task UpdateAsync(TestApp app, Func<GamesDbContext, Task> update)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await update(scope.ServiceProvider.GetRequiredService<GamesDbContext>());
    }

    [Fact]
    public async Task A_source_that_does_not_answer_is_not_a_game_without_a_hero()
    {
        var (steam, igdb, clock) = (new FakeSteam(), new FakeIgdb(), new TestClock());
        steam.ImagesStatus = HttpStatusCode.ServiceUnavailable;
        await using var app = await StartAsync(steam, igdb, clock);
        using var browser = app.Browser();
        var games = await ReadAllAsync(app, browser);

        using var hero = await browser.GetAsync($"/api/v1/games/{games["Portal 2"]}/hero", TestContext.Current.CancellationToken);
        Assert.Equal("no-store", hero.Headers.CacheControl?.ToString());
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "hero_unavailable"), await Task.FromResult(hero).RefusalAsync());
    }

    [Fact]
    public async Task An_unknown_game_has_no_hero()
    {
        var (steam, igdb, clock) = (new FakeSteam(), new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(steam, igdb, clock);
        using var browser = app.Browser();
        await ReadAllAsync(app, browser);

        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_game"),
            await browser.GetAsync($"/api/v1/games/{Guid.NewGuid()}/hero", TestContext.Current.CancellationToken).RefusalAsync());
    }

    /// <summary>The kept files, by their path under <c>images/</c>.</summary>
    private string[] Files()
    {
        var root = Path.Combine(_data, "images");
        return Directory.Exists(root)
            ? [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .Where(file => !file.StartsWith("tmp/", StringComparison.Ordinal))]
            : [];
    }

    /// <summary>The app, keeping its images in this test's directory and given IGDB's access.</summary>
    private Task<TestApp> StartAsync(FakeSteam steam, FakeIgdb igdb, TestClock clock)
    {
        var settings = FakeIgdb.Settings();
        settings["RESPAWN_DATA_DIR"] = _data;
        return steam.StartAppAsync(settings, services =>
        {
            igdb.Reach(services);
            services.AddSingleton<TimeProvider>(clock);
        });
    }

    /// <summary>A Steam account linked, its library synced, its store and IGDB asked about its games.
    /// Returns the games by name.</summary>
    private static async Task<Dictionary<string, Guid>> ReadAllAsync(TestApp app, HttpClient browser)
    {
        await LinkAsync(app, browser);
        await TurnAsync<SyncScheduler>(app);
        await TurnAsync<CoverScheduler>(app);
        await TurnAsync<GameDataScheduler>(app);
        return (await browser.GetAsync("/api/v1/library?limit=500").JsonAsync()).GetProperty("games").EnumerateArray()
            .ToDictionary(game => game.GetProperty("name").GetString() ?? "", game => game.GetProperty("game_id").GetGuid());
    }
}
