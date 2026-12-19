using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>What IGDB knows of the catalogue's games: asked on a schedule of its own, a few games a turn,
/// and kept once for the whole instance. IGDB is never called: its recorded answers are played back in
/// memory, and a turn of the schedule is run by hand.</summary>
public sealed class GameDataTests
{
    /// <summary>Portal 2, Half-Life 2 and Portal, which IGDB knows, and a game it does not.</summary>
    private static readonly string[] AppIds = ["620", "220", "400", "3999990"];

    [Fact]
    public async Task The_catalogues_games_are_asked_about_and_what_igdb_says_is_kept_once()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock);
        var entries = await AddGamesAsync(app, AppIds);

        Assert.Equal(1, await TurnAsync(app));

        // One question per kind, each about every game at once.
        Assert.Equal(["/v4/external_games", "/v4/games", "/v4/game_time_to_beats"], igdb.Requests.Select(request => request.Address.AbsolutePath));
        Assert.Contains("""uid = ("220","3999990","400","620")""", igdb.Requests[0].Query, StringComparison.Ordinal);
        Assert.Contains("where id = (71,72,233);", igdb.Requests[1].Query, StringComparison.Ordinal);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();

        // Which IGDB game each one is, and that IGDB was asked: the one it does not know included.
        var asked = await db.StoreEntries.AsNoTracking().ToDictionaryAsync(e => e.ExternalId, e => (e.IgdbId, e.IgdbAskedAt), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((72L, clock.Now), asked["620"]);
        Assert.Equal((233L, clock.Now), asked["220"]);
        Assert.Equal((71L, clock.Now), asked["400"]);
        Assert.Equal(((long?)null, clock.Now), asked["3999990"]);

        // What IGDB says of its games, once each.
        var games = await db.IgdbGames.AsNoTracking().ToDictionaryAsync(g => g.IgdbId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([71L, 72L, 233L], games.Keys.Order());
        var portal2 = games[72];
        Assert.Equal(
            ("Portal 2", "portal-2", "https://www.igdb.com/games/portal-2", "co0fake72", clock.Now),
            (portal2.Name, portal2.Slug, portal2.Url, portal2.CoverImageId, portal2.ReadAt));
        Assert.Equal(["Shooter", "Puzzle", "Adventure"], portal2.Genres);
        Assert.Equal(["Science fiction", "Comedy"], portal2.Themes);
        Assert.Equal((26100, 34200, 75600, 412), (portal2.HastilySeconds, portal2.NormallySeconds, portal2.CompletelySeconds, portal2.TimeToBeatCount));
        Assert.Equal(((int?)null, (int?)null, (int?)null, (int?)null), (games[71].HastilySeconds, games[71].NormallySeconds, games[71].CompletelySeconds, games[71].TimeToBeatCount));

        // Its answers, untouched and the instance's, not an account's.
        var snapshots = (await db.RawSnapshots.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).OrderBy(s => s.Kind, StringComparer.Ordinal).ToList();
        Assert.Equal(["external-games", "game-time-to-beats", "games"], snapshots.Select(s => s.Kind));
        Assert.All(snapshots, snapshot => Assert.Equal(("igdb", (Guid?)null), (snapshot.Source, snapshot.LinkedAccountId)));
        Assert.Equal(FakeIgdb.Recorded("games.json"), snapshots[2].Payload);

        // The catalogue's games are left as they were: their names, and one record each.
        Assert.Equal(4, await db.Games.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.All(await db.Games.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken), game => Assert.Null(game.IgdbId));
        Assert.Equal(4, entries.Count);

        Assert.Contains("game data: store steam: the game database knows 3 of the games asked about, and not 1", app.Logs.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_games_of_a_store_that_are_one_igdb_game_share_its_record_and_stay_two()
    {
        var igdb = new FakeIgdb
        {
            // Steam's 620 and 1620 are both Portal 2 for IGDB, and 400 is two of IGDB's games.
            Body = """
                [{"id":1,"game":72,"uid":"620","external_game_source":1},
                 {"id":2,"game":72,"uid":"1620","external_game_source":1},
                 {"id":3,"game":9071,"uid":"400","external_game_source":1},
                 {"id":4,"game":71,"uid":"400","external_game_source":1}]
                """,
        };
        await using var app = await StartAsync(igdb, new TestClock());
        await AddGamesAsync(app, ["620", "1620", "400"]);

        Assert.Equal(1, await TurnAsync(app));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var matched = await db.StoreEntries.AsNoTracking().ToDictionaryAsync(e => e.ExternalId, e => e.IgdbId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(72L, matched["620"]);
        Assert.Equal(72L, matched["1620"]);
        // The smallest of the two, the same at every turn.
        Assert.Equal(71L, matched["400"]);
        Assert.Contains("where id = (71,72);", igdb.Requests[1].Query, StringComparison.Ordinal);

        // One record of Portal 2 for both, and still three games in the catalogue: nothing is merged.
        Assert.Equal([71L, 72L], (await db.IgdbGames.AsNoTracking().Select(g => g.IgdbId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Order());
        Assert.Equal(3, await db.Games.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(3, await db.StoreEntries.Select(e => e.GameId).Distinct().CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_game_igdb_knows_is_asked_about_again_after_a_month_and_one_it_does_not_after_a_week()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock);
        await AddGamesAsync(app, AppIds);
        Assert.Equal(1, await TurnAsync(app));

        // Nothing is due until then.
        clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(3, igdb.Requests.Count);

        // A week on: the game IGDB did not know, alone. Still unknown: nothing to read of it.
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(4, igdb.Requests.Count);
        Assert.Contains("""uid = ("3999990")""", igdb.Requests[3].Query, StringComparison.Ordinal);

        // A month on: the three it knew, and what it says of them is replaced; the one it did not know
        // is asked about again with them, its week being over too.
        igdb.GamesBody = igdb.GamesBody.Replace("\"Portal 2\"", "\"Portal 2: renamed\"", StringComparison.Ordinal);
        clock.Advance(TimeSpan.FromDays(23) - TimeSpan.FromMinutes(3));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Contains("""uid = ("3999990")""", igdb.Requests[4].Query, StringComparison.Ordinal);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Contains("""uid = ("220","400","620")""", igdb.Requests[5].Query, StringComparison.Ordinal);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var portal2 = await db.IgdbGames.AsNoTracking().SingleAsync(g => g.IgdbId == 72, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(("Portal 2: renamed", clock.Now), (portal2.Name, portal2.ReadAt));
        Assert.Equal(3, await db.IgdbGames.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_library_is_asked_about_a_few_games_a_turn_never_asked_first()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock, new() { ["RESPAWN_IGDB_GAMES_PER_TURN"] = "3" });
        await AddGamesAsync(app, AppIds);

        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(0, await TurnAsync(app));

        // Three then one, in two questions about the games of the store, each game once.
        var asked = igdb.Requests.Where(request => request.Address.AbsolutePath == "/v4/external_games").Select(Uids).ToList();
        Assert.Equal([3, 1], asked.Select(ids => ids.Length));
        Assert.Equal(AppIds.Order(StringComparer.Ordinal), asked.SelectMany(ids => ids).Order(StringComparer.Ordinal));
        Assert.Contains("IGDB is asked about the games, 3 at most every few minutes", app.Logs.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_client_id_and_secret_igdb_is_never_asked_and_the_start_says_so()
    {
        var igdb = new FakeIgdb();
        await using var app = await StartAsync(igdb, new TestClock(), new()
        {
            ["RESPAWN_IGDB_CLIENT_ID"] = null,
            ["RESPAWN_IGDB_CLIENT_SECRET"] = null,
            ["RESPAWN_IGDB_CLIENT_ID_FILE"] = "",
            ["RESPAWN_IGDB_CLIENT_SECRET_FILE"] = "",
        });
        await AddGamesAsync(app, AppIds);

        Assert.Equal(0, await TurnAsync(app));

        Assert.Empty(igdb.Requests);
        Assert.Empty(igdb.TokenRequests);
        Assert.Equal(1, app.Logs.Count("no IGDB client id and secret"));
        Assert.Equal(0, app.Logs.Count("game data:"));
    }

    [Theory]
    [InlineData("ab12-cd34", "ef56gh78ij90")]
    [InlineData("ab12cd34", "ef56-gh78ij90")]
    public async Task A_malformed_client_id_or_secret_is_said_so_at_the_start_and_never_sent(string clientId, string clientSecret)
    {
        var igdb = new FakeIgdb();
        await using var app = await StartAsync(igdb, new TestClock(), new()
        {
            ["RESPAWN_IGDB_CLIENT_ID"] = clientId,
            ["RESPAWN_IGDB_CLIENT_SECRET"] = clientSecret,
        });
        await AddGamesAsync(app, AppIds);

        Assert.Equal(0, await TurnAsync(app));

        Assert.Empty(igdb.Requests);
        Assert.Empty(igdb.TokenRequests);
        Assert.Equal(1, app.Logs.Count("Warning the IGDB client id or secret (RESPAWN_IGDB_CLIENT_ID, RESPAWN_IGDB_CLIENT_SECRET, or their files) is malformed"));
        Assert.Equal(0, app.Logs.Count("no IGDB client id and secret"));
        Assert.DoesNotContain(clientId, app.Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(clientSecret, app.Logs.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Igdb_that_stops_answering_keeps_nothing_of_the_batch_is_said_once_and_asked_again_an_hour_later()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock);
        await AddGamesAsync(app, AppIds);

        // The games of the store are matched, then IGDB fails on what it knows of them.
        igdb.AnswerFor = (_, query) => query.StartsWith("fields name", StringComparison.Ordinal) ? (HttpStatusCode.TooManyRequests, "") : null;
        Assert.Equal(1, await TurnAsync(app));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            Assert.All(await db.StoreEntries.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken), entry => Assert.Equal(((long?)null, (DateTimeOffset?)null), (entry.IgdbId, entry.IgdbAskedAt)));
            Assert.Empty(await db.IgdbGames.ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
            Assert.Empty(await db.RawSnapshots.ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        }

        Assert.Equal(1, app.Logs.Count("game data: store steam could not be read (unavailable)"));

        // Left alone for an hour.
        var asked = igdb.Requests.Count;
        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(0, await TurnAsync(app));
        Assert.Equal(asked, igdb.Requests.Count);

        // Then asked again, and kept; the log says it is over.
        igdb.AnswerFor = null;
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(1, app.Logs.Count("game data: store steam is read again"));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.Equal(3, await scope.ServiceProvider.GetRequiredService<GamesDbContext>().IgdbGames.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task A_game_igdb_names_but_says_nothing_of_is_taken_as_unknown_and_asked_again_within_a_week()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        // IGDB says Steam's 400 is its game 71, then nothing of game 71.
        igdb.GamesBody = """[{"id":72,"name":"Portal 2"},{"id":233,"name":"Half-Life 2"}]""";
        await using var app = await StartAsync(igdb, clock);
        await AddGamesAsync(app, AppIds);

        Assert.Equal(1, await TurnAsync(app));

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var asked = await db.StoreEntries.AsNoTracking().ToDictionaryAsync(e => e.ExternalId, e => e.IgdbId, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Null(asked["400"]);
            Assert.Equal(72L, asked["620"]);
            Assert.Equal([72L, 233L], (await db.IgdbGames.AsNoTracking().Select(g => g.IgdbId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Order());
        }

        Assert.Contains("the game database knows 2 of the games asked about, and not 2", app.Logs.Text, StringComparison.Ordinal);

        // A week on, asked again with the game IGDB does not know.
        clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal(["3999990", "400"], Uids(igdb.Requests.Last(request => request.Address.AbsolutePath == "/v4/external_games")).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task What_igdb_said_of_a_game_no_store_game_is_any_more_is_forgotten()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock);
        await AddGamesAsync(app, ["620", "1620", "400"]);
        igdb.Body = """
            [{"id":1,"game":72,"uid":"620","external_game_source":1},
             {"id":2,"game":72,"uid":"1620","external_game_source":1},
             {"id":3,"game":71,"uid":"400","external_game_source":1}]
            """;
        Assert.Equal(1, await TurnAsync(app));

        // A month on, IGDB knows 400 no more, and takes 1620 for Half-Life 2.
        igdb.Body = """
            [{"id":1,"game":72,"uid":"620","external_game_source":1},
             {"id":2,"game":233,"uid":"1620","external_game_source":1}]
            """;
        clock.Advance(TimeSpan.FromDays(30) + TimeSpan.FromMinutes(1));
        Assert.Equal(1, await TurnAsync(app));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        // Portal is no store game's any more; Portal 2 is still 620's.
        Assert.Equal([72L, 233L], (await db.IgdbGames.AsNoTracking().Select(g => g.IgdbId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Order());
    }

    [Fact]
    public async Task Games_whose_answer_cannot_be_read_three_turns_in_a_row_are_set_aside_for_the_others()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock, new() { ["RESPAWN_IGDB_GAMES_PER_TURN"] = "3" });
        await AddGamesAsync(app, AppIds);

        // The same first three games, an answer that cannot be read: twice, nothing is kept.
        igdb.AnswerFor = (_, query) => query.StartsWith("fields game,uid", StringComparison.Ordinal) ? (HttpStatusCode.OK, "not a list") : null;
        Assert.Equal(1, await TurnAsync(app));
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(1, await TurnAsync(app));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            Assert.All(await db.StoreEntries.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken), entry => Assert.Null(entry.IgdbAskedAt));
        }

        // The third time, they are set aside as asked, and the log says so.
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(1, await TurnAsync(app));
        var firstThree = Uids(igdb.Requests.Last());
        Assert.Contains("3 games set aside after 3 unreadable answers in a row", app.Logs.Text, StringComparison.Ordinal);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var asked = await db.StoreEntries.AsNoTracking().ToDictionaryAsync(e => e.ExternalId, e => (e.IgdbId, e.IgdbAskedAt), cancellationToken: TestContext.Current.CancellationToken);
            Assert.All(firstThree, id => Assert.Equal(((long?)null, (DateTimeOffset?)clock.Now), asked[id]));
        }

        // An hour on, the game after them is asked about.
        igdb.AnswerFor = null;
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(1, await TurnAsync(app));
        var last = Uids(igdb.Requests.Last(request => request.Address.AbsolutePath == "/v4/external_games"));
        Assert.Equal(AppIds.Except(firstThree, StringComparer.Ordinal), last);
    }

    [Fact]
    public async Task Games_igdb_knew_keep_what_it_said_when_their_answer_cannot_be_read_three_turns_in_a_row()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock);
        await AddGamesAsync(app, AppIds);
        Assert.Equal(1, await TurnAsync(app));

        // A month on, the three games IGDB knew are due again, and IGDB answers what cannot be read.
        clock.Advance(TimeSpan.FromDays(31));
        igdb.AnswerFor = (_, query) => query.StartsWith("fields game,uid", StringComparison.Ordinal) ? (HttpStatusCode.OK, "not a list") : null;
        for (var turn = 0; turn < 3; turn++)
        {
            Assert.Equal(1, await TurnAsync(app));
            clock.Advance(TimeSpan.FromMinutes(61));
        }

        Assert.Contains("unreadable answers in a row", app.Logs.Text, StringComparison.Ordinal);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Equal(3, await db.IgdbGames.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(3, await db.StoreEntries.CountAsync(e => e.IgdbId != null, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_text_of_igdb_with_a_character_postgresql_refuses_does_not_lose_the_batch()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock);
        await AddGamesAsync(app, AppIds);
        igdb.GamesBody = igdb.GamesBody.Replace("\"Portal 2\"", "\"Portal\\u00002\"", StringComparison.Ordinal);

        await TurnAsync(app);

        Assert.DoesNotContain("0x00", app.Logs.Text, StringComparison.Ordinal);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        Assert.Equal(3, await db.IgdbGames.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.All(await db.StoreEntries.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken), entry => Assert.NotNull(entry.IgdbAskedAt));
    }

    [Fact]
    public async Task Half_a_surrogate_pair_in_a_text_of_igdb_leaves_that_text_out_and_keeps_the_other_games()
    {
        var (igdb, clock) = (new FakeIgdb(), new TestClock());
        await using var app = await StartAsync(igdb, clock);
        await AddGamesAsync(app, AppIds);

        // In the name of Portal 2, and in the id that says which Steam game Portal is.
        igdb.GamesBody = igdb.GamesBody.Replace("\"Portal 2\"", "\"Portal \\ud800\"", StringComparison.Ordinal);
        igdb.Body = igdb.Body.Replace("\"400\"", "\"400\\ud800\"", StringComparison.Ordinal);

        Assert.Equal(1, await TurnAsync(app));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var asked = await db.StoreEntries.AsNoTracking().ToDictionaryAsync(e => e.ExternalId, e => (e.IgdbId, e.IgdbAskedAt), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((72L, clock.Now), asked["620"]);
        Assert.Equal((233L, clock.Now), asked["220"]);
        Assert.Equal(((long?)null, clock.Now), asked["400"]);
        var games = await db.IgdbGames.AsNoTracking().ToDictionaryAsync(g => g.IgdbId, g => (g.Name, g.Slug), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([72L, 233L], games.Keys.Order());
        Assert.Equal((null, "portal-2"), games[72]);
        Assert.Equal("Half-Life 2", games[233].Name);
    }

    private static Task<TestApp> StartAsync(FakeIgdb igdb, TestClock clock, Dictionary<string, string?>? settings = null) =>
        igdb.StartAppAsync(settings, services => services.AddSingleton<TimeProvider>(clock));

    /// <summary>Steam games in the catalogue, as a sync would have added them: a record and a store
    /// entry each. Returns the store entries by app id.</summary>
    private static async Task<Dictionary<string, Guid>> AddGamesAsync(TestApp app, IEnumerable<string> appIds)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        var entries = new Dictionary<string, Guid>();
        foreach (var appId in appIds)
        {
            var game = new GameRow { Id = Guid.CreateVersion7(), Name = "App " + appId, CreatedAt = DateTimeOffset.UtcNow };
            var entry = new StoreEntryRow { Id = Guid.CreateVersion7(), GameId = game.Id, Source = "steam", ExternalId = appId, Name = game.Name, CreatedAt = game.CreatedAt };
            db.Games.Add(game);
            db.StoreEntries.Add(entry);
            entries[appId] = entry.Id;
        }

        await db.SaveChangesAsync();
        return entries;
    }

    /// <summary>One turn of the schedule, as the app's timer runs it. Returns how many stores' games
    /// were asked about.</summary>
    private static Task<int> TurnAsync(TestApp app) =>
        TurnAsync<GameDataScheduler>(app);

    /// <summary>The Steam app ids a question about the games of the store names.</summary>
    private static string[] Uids(IgdbRequest request)
    {
        var query = request.Query;
        var start = query.IndexOf("uid = (", StringComparison.Ordinal) + "uid = (".Length;
        return query[start..query.IndexOf(')', start)].Split(',').Select(id => id.Trim('"')).ToArray();
    }
}
