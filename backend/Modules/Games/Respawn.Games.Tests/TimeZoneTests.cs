using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>The time zone an account's days are counted in: UTC while it has none, its own once set, for
/// the history, the months and the years, what was played before it was set included. No store is called.</summary>
public sealed class TimeZoneTests
{
    /// <summary>A quarter of an hour before midnight in UTC: already the first of January in Paris.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 23, 45, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_days_months_and_years_follow_the_accounts_time_zone_once_set_what_was_played_before_included()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var account = await LinkAsync(app, await OwnerAsync(browser), "76561190000000001");

        // An hour of Portal 2, last played at half past eleven in UTC: half past midnight in Paris.
        await RecordAsync(app, account.Id, Now.AddHours(-13), ("620", "Portal 2", 90));
        await RecordAsync(app, account.Id, Now.AddMinutes(-5), Now.AddMinutes(-15), ("620", "Portal 2", 150));
        var portal2 = (await GamesAsync(app))["620"];

        Assert.Equal(JsonValueKind.Null, (await browser.GetAsync("/api/v1/library/time-zone", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("time_zone").ValueKind);
        Assert.Equal([(new DateOnly(2026, 12, 31), portal2, 3600L)], await DaysAsync(browser));
        Assert.Equal([(2026, 3600L)], await YearsAsync(browser));

        var set = await browser.PutAsJsonAsync("/api/v1/library/time-zone", new { time_zone = "Europe/Paris" }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal("Europe/Paris", set.GetProperty("time_zone").GetString());
        Assert.Equal("Europe/Paris", (await browser.GetAsync("/api/v1/library/time-zone", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("time_zone").GetString());

        // The hour is of the first of January now, and so of 2027, which has begun in Paris; 2026 is still
        // counted from the first reading, with nothing played in it.
        Assert.Equal([(new DateOnly(2027, 1, 1), portal2, 3600L)], await DaysAsync(browser));
        Assert.Equal([(2026, 0L), (2027, 3600L)], await YearsAsync(browser));
        var month = await browser.GetAsync("/api/v1/library/months/2027-01", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(portal2, Assert.Single(month.GetProperty("games").EnumerateArray()).GetProperty("game_id").GetGuid());

        // A reading recorded from now on counts its day in the zone too: ten minutes more, read at twenty to
        // midnight in UTC, with no last session to date them.
        await RecordAsync(app, account.Id, Now.AddMinutes(-4), ("620", "Portal 2", 160));
        Assert.Equal([(new DateOnly(2027, 1, 1), portal2, 4200L)], await DaysAsync(browser));

        // Back to UTC by its name: every day is written again.
        await browser.PutAsJsonAsync("/api/v1/library/time-zone", new { time_zone = "UTC" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([(new DateOnly(2026, 12, 31), portal2, 4200L)], await DaysAsync(browser));
    }

    [Fact]
    public async Task One_accounts_time_zone_leaves_the_others_days_as_they_were()
    {
        await using var app = await StartAsync();
        using var first = app.Browser();
        var mine = await LinkAsync(app, await OwnerAsync(first), "76561190000000001");
        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        var theirs = await LinkAsync(app, await OwnerAsync(other, "second@example.org"), "76561190000000002");
        foreach (var account in new[] { mine.Id, theirs.Id })
        {
            await RecordAsync(app, account, Now.AddHours(-13), ("620", "Portal 2", 90));
            await RecordAsync(app, account, Now.AddMinutes(-5), Now.AddMinutes(-15), ("620", "Portal 2", 150));
        }

        await first.PutAsJsonAsync("/api/v1/library/time-zone", new { time_zone = "Europe/Paris" }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new DateOnly(2027, 1, 1), Assert.Single(await DaysAsync(first)).Date);
        Assert.Equal(new DateOnly(2026, 12, 31), Assert.Single(await DaysAsync(other)).Date);
    }

    [Fact]
    public async Task A_zone_that_moves_no_day_writes_none_again()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        var account = await LinkAsync(app, await OwnerAsync(browser), "76561190000000001");
        await RecordAsync(app, account.Id, Now.AddHours(-13), ("620", "Portal 2", 90));
        await RecordAsync(app, account.Id, Now.AddMinutes(-5), Now.AddMinutes(-15), ("620", "Portal 2", 150));

        // A day moved by hand, which only writing the days again would put back.
        var moved = new DateOnly(2026, 6, 1);
        await MoveDaysAsync(app, moved);

        // UTC while none was set, then the same zone again: kept, every day left where it was.
        foreach (var zone in new[] { "UTC", "UTC" })
        {
            var set = await browser.PutAsJsonAsync("/api/v1/library/time-zone", new { time_zone = zone }, cancellationToken: TestContext.Current.CancellationToken).JsonAsync();
            Assert.Equal("UTC", set.GetProperty("time_zone").GetString());
            Assert.Equal(moved, Assert.Single(await DaysAsync(browser)).Date);
        }

        Assert.Equal("UTC", (await browser.GetAsync("/api/v1/library/time-zone", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("time_zone").GetString());

        // Another zone writes them all again.
        await browser.PutAsJsonAsync("/api/v1/library/time-zone", new { time_zone = "Europe/Paris" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new DateOnly(2027, 1, 1), Assert.Single(await DaysAsync(browser)).Date);
        await MoveDaysAsync(app, moved);
        await browser.PutAsJsonAsync("/api/v1/library/time-zone", new { time_zone = "Europe/Paris" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(moved, Assert.Single(await DaysAsync(browser)).Date);
    }

    [Theory]
    [InlineData("Not/A_Zone")]
    [InlineData("UTC+3")] // an offset written as a name, which the database reads the other way round
    [InlineData("Romance Standard Time")] // Windows' name of Paris' zone: the runtime knows it, the database does not
    public async Task A_name_that_is_not_an_iana_time_zone_both_know_is_refused(string name)
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        Assert.Equal(
            (HttpStatusCode.BadRequest, "unknown_time_zone"),
            await browser.PutAsJsonAsync("/api/v1/library/time-zone", new { time_zone = name }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(JsonValueKind.Null, (await browser.GetAsync("/api/v1/library/time-zone", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("time_zone").ValueKind);
    }

    [Fact]
    public async Task The_time_zone_needs_a_session()
    {
        await using var app = await StartAsync();
        using var browser = app.Browser();

        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await browser.GetAsync("/api/v1/library/time-zone", TestContext.Current.CancellationToken).RefusalAsync());
    }

    private static Task<TestApp> StartAsync() =>
        TestApp.StartAsync(services: services => services.AddSingleton<TimeProvider>(new TestClock { Now = Now }));

    private static async Task MoveDaysAsync(TestApp app, DateOnly day)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GamesDbContext>().PlaytimeGains
            .ExecuteUpdateAsync(gains => gains.SetProperty(gain => gain.Day, day), TestContext.Current.CancellationToken);
    }

    /// <summary>The history, flat: one item per day and game.</summary>
    private static async Task<(DateOnly Date, Guid Game, long Seconds)[]> DaysAsync(HttpClient browser) =>
    [
        .. (await browser.GetAsync("/api/v1/library/history").JsonAsync()).GetProperty("days").EnumerateArray().SelectMany(day =>
            day.GetProperty("games").EnumerateArray().Select(game => (
                DateOnly.ParseExact(day.GetProperty("date").GetString()!, "yyyy-MM-dd"),
                game.GetProperty("game_id").GetGuid(),
                game.GetProperty("seconds").GetInt64()))),
    ];

    private static async Task<(int Year, long Seconds)[]> YearsAsync(HttpClient browser) =>
    [
        .. (await browser.GetAsync("/api/v1/library/years").JsonAsync()).GetProperty("years").EnumerateArray()
            .Select(year => (year.GetProperty("year").GetInt32(), year.GetProperty("seconds").GetInt64())),
    ];
}
