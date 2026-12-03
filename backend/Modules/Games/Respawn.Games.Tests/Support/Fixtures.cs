using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Ports;
using Respawn.Testing;

namespace Respawn.Games.Tests.Support;

/// <summary>What the tests of the module set up the same way: an owner, a linked account, another account
/// that owns the same games, a reading of a library, a use case called in a scope of its own, a turn of a
/// schedule run by hand, and the values they share. A test
/// class brings them in with <c>using static</c>; one that needs its own keeps a method of the same
/// name, which then wins.</summary>
internal static class Fixtures
{
    /// <summary>A SteamID in the shape of Steam's. Nobody's.</summary>
    public const string SteamId = "76561190000000001";

    /// <summary>The SteamID of the account <see cref="OtherAccountAsync"/> links.</summary>
    public const string OtherSteamId = "76561190000000002";

    /// <summary>A day of November 2026, at the hour a daily reading would be taken.</summary>
    public static DateTimeOffset Day(int day) => new(2026, 11, day, 6, 0, 0, TimeSpan.Zero);

    /// <summary>The recorded cover, as Steam's image host answers it.</summary>
    public static readonly byte[] Jpeg = FakeSteam.RecordedBytes("cover.jpg");

    /// <summary>The start of an image's SHA-256, as a kept file's name holds it.</summary>
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];

    /// <summary>A new account of the instance, signed in with this browser. Returns its id.</summary>
    public static async Task<Guid> OwnerAsync(HttpClient browser, string email = "first@example.org") =>
        (await browser.RegisterAsync(email).JsonAsync()).GetProperty("id").GetGuid();

    /// <summary>The account of the instance a linked account belongs to.</summary>
    public static async Task<Guid> OwnerAsync(TestApp app, Guid linkedAccount)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        return (await db.LinkedAccounts.AsNoTracking().SingleAsync(a => a.Id == linkedAccount)).OwnerId;
    }

    /// <summary>A Steam account linked to an owner.</summary>
    public static Task<LinkedAccount> LinkAsync(TestApp app, Guid owner, string externalId, string? displayName = null) =>
        UseAsync(app, library => library.LinkAccountAsync(owner, "steam", externalId, displayName, default));

    /// <summary>An account of the instance, signed in, with a Steam account linked to it. Returns the
    /// linked account.</summary>
    public static async Task<Guid> LinkAsync(
        TestApp app, HttpClient browser, string steamId = SteamId, string email = "first@example.org", string source = "steam")
    {
        var owner = await OwnerAsync(browser, email);
        return (await UseAsync(app, library => library.LinkAccountAsync(owner, source, steamId, null, default))).Id;
    }

    /// <summary>Another account of the instance, signed in with a browser of its own. With the same library,
    /// a Steam account of its own is linked to it and read, now, listing every game the accounts linked so
    /// far own, with the time they last said: what one account says or does of a game is then checked
    /// against an account that owns it too, not against one that owns nothing. Only Steam's games are
    /// listed: the account linked is a Steam one.</summary>
    public static async Task<HttpClient> OtherAccountAsync(TestApp app, bool withSameLibrary)
    {
        TestDatabase.OpenRegistration();
        var browser = app.Browser();
        var owner = await OwnerAsync(browser, "second@example.org");
        if (!withSameLibrary)
        {
            return browser;
        }

        OwnedItem[] items;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var owned = await (
                from ownership in db.Ownerships.AsNoTracking()
                join entry in db.StoreEntries.AsNoTracking() on ownership.StoreEntryId equals entry.Id
                where ownership.UnlistedSince == null && entry.Source == "steam"
                select new { entry.ExternalId, entry.Name, ownership.PlaytimeSeconds, ownership.LastPlayedAt }).ToListAsync();
            items =
            [
                .. owned.DistinctBy(game => game.ExternalId).Select(game => new OwnedItem(
                    game.ExternalId,
                    game.Name,
                    game.PlaytimeSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
                    game.LastPlayedAt)),
            ];
        }

        Assert.NotEmpty(items);
        var linked = await LinkAsync(app, owner, OtherSteamId);
        await RecordAsync(app, linked.Id, app.Services.GetRequiredService<TimeProvider>().GetUtcNow(), items);
        return browser;
    }

    /// <summary>A reading of a library: each game with the total its store gives, in minutes, or none.</summary>
    public static Task<Guid> RecordAsync(
        TestApp app, Guid account, DateTimeOffset takenAt, params (string Id, string? Name, int? Minutes)[] items) =>
        RecordAsync(app, account, takenAt, [.. items.Select(item => Item(item.Id, item.Name, item.Minutes))]);

    /// <summary>The same, saying whether it is the whole library.</summary>
    public static Task<Guid> RecordAsync(
        TestApp app, Guid account, DateTimeOffset takenAt, bool complete, params (string Id, string? Name, int? Minutes)[] items) =>
        RecordAsync(app, account, takenAt, [.. items.Select(item => Item(item.Id, item.Name, item.Minutes))], complete);

    /// <summary>The same, the store saying when each game was last played.</summary>
    public static Task<Guid> RecordAsync(
        TestApp app, Guid account, DateTimeOffset takenAt, DateTimeOffset lastPlayedAt, params (string Id, string? Name, int? Minutes)[] items) =>
        RecordAsync(app, account, takenAt, [.. items.Select(item => Item(item.Id, item.Name, item.Minutes, lastPlayedAt))]);

    /// <summary>A reading of a library, as a sync records it. Returns the reading.</summary>
    public static Task<Guid> RecordAsync(
        TestApp app, Guid account, DateTimeOffset takenAt, OwnedItem[] items, bool complete = false, string payload = "{}") =>
        UseAsync(app, library => library.RecordLibraryAsync(account, new LibraryReading("owned-games", takenAt, payload, items, complete), default));

    /// <summary>A game of a reading, its times in minutes.</summary>
    public static OwnedItem Item(string id, string? name, int? minutes, DateTimeOffset? lastPlayedAt = null, int? recentMinutes = null) =>
        new(
            id,
            name,
            minutes is { } total ? TimeSpan.FromMinutes(total) : null,
            lastPlayedAt,
            recentMinutes is { } recent ? TimeSpan.FromMinutes(recent) : null);

    /// <summary>The games of the catalogue, by the id their store entry has in the store.</summary>
    public static async Task<Dictionary<string, Guid>> GamesAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        return await db.StoreEntries.AsNoTracking().ToDictionaryAsync(e => e.ExternalId, e => e.GameId);
    }

    /// <summary>The games of the browser's library, by name; a game its store gives no name for is under "".</summary>
    public static async Task<Dictionary<string, Guid>> GamesAsync(HttpClient browser) =>
        (await browser.GetAsync("/api/v1/library?limit=500").JsonAsync()).GetProperty("games").EnumerateArray()
            .ToDictionary(game => game.GetProperty("name").GetString() ?? "", game => game.GetProperty("game_id").GetGuid());

    /// <summary>Waits for what another task does to show: a request waiting its turn, a wait begun. The
    /// condition decides, not a length of time; the limit is only there so that a test that is wrong ends.</summary>
    public static async Task UntilAsync(Func<bool> condition)
    {
        var limit = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTimeOffset.UtcNow < limit, "what was awaited never happened");
            await Task.Delay(5);
        }
    }

    /// <summary>A use case, called as a connector or a scheduler will: in a scope of its own.</summary>
    public static async Task<T> UseAsync<T>(TestApp app, Func<ILibraryService, Task<T>> use)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<ILibraryService>());
    }

    /// <summary>One turn of a schedule, as the app's timer runs it. Returns how many of its turns ended:
    /// what that counts is each schedule's.</summary>
    public static Task<int> TurnAsync<TScheduler>(TestApp app)
        where TScheduler : IHostedService =>
        Assert.Single(app.Services.GetServices<IHostedService>().OfType<TScheduler>()) switch
        {
            DueScheduler<Guid> byAccount => byAccount.RunDueAsync(default),
            DueScheduler<string> byStore => byStore.RunDueAsync(default),
            var other => throw new InvalidOperationException($"{other.GetType().Name} is not a schedule."),
        };
}
