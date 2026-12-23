using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>The instance's answers removed once they are older than 90 days, a batch at a time, on a schedule of
/// their own; a linked account's answers, its history, are never touched. A turn of the schedule is run by hand.</summary>
public sealed class RetentionTests
{
    [Fact]
    public async Task The_instances_answers_older_than_ninety_days_are_removed_and_a_linked_accounts_stay()
    {
        var clock = new TestClock();
        await using var app = await new FakeSteam().StartAppAsync(services: services => services.AddSingleton<TimeProvider>(clock));
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        var kept = SnapshotRetention.InstanceAnswersKept;

        // More old answers than one batch removes, one just young enough, and a linked account's as old.
        var old = Enumerable.Range(0, SnapshotRetention.Batch + 3).Select(i => Answer(clock.Now - kept - TimeSpan.FromMinutes(i + 1))).ToList();
        var young = Answer(clock.Now - kept + TimeSpan.FromMinutes(1));
        var personal = Answer(clock.Now - kept - TimeSpan.FromDays(400), account);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            db.RawSnapshots.AddRange([.. old, young, personal]);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, await TurnAsync<SnapshotRetentionScheduler>(app));
        Assert.Equal(new[] { personal.Id, young.Id }.Order(), (await IdsAsync(app)).Order());

        // Nothing more is due until the young one ages.
        Assert.Equal(0, await TurnAsync<SnapshotRetentionScheduler>(app));
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await TurnAsync<SnapshotRetentionScheduler>(app));
        Assert.Equal([personal.Id], await IdsAsync(app));
    }

    [Fact]
    public async Task An_old_answer_of_the_instance_a_table_points_to_is_kept_and_never_due()
    {
        var clock = new TestClock();
        await using var app = await new FakeSteam().StartAppAsync(services: services => services.AddSingleton<TimeProvider>(clock));
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        var pointed = Answer(clock.Now - SnapshotRetention.InstanceAnswersKept - TimeSpan.FromDays(1));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            db.RawSnapshots.Add(pointed);
            db.YearReviews.Add(new YearReviewRow { LinkedAccountId = account, Year = 2020, SnapshotId = pointed.Id });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, await TurnAsync<SnapshotRetentionScheduler>(app));
        Assert.Contains(pointed.Id, await IdsAsync(app));
    }

    /// <summary>The removal skips every answer one of these tables points to: a table that points to the
    /// answers and is missing from it would have its delete refused at every turn.</summary>
    [Fact]
    public async Task Every_table_that_points_to_an_answer_is_one_the_removal_skips()
    {
        await using var app = await new FakeSteam().StartAppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<GamesDbContext>().Model;

        var pointing = model.GetEntityTypes()
            .SelectMany(entity => entity.GetForeignKeys())
            .Where(key => key.PrincipalEntityType.ClrType == typeof(RawSnapshotRow))
            .Select(key => key.DeclaringEntityType.ClrType.Name)
            .Order();

        Assert.Equal(
            new[]
            {
                nameof(ObservationRow), nameof(PlaytimeGainRow), nameof(OwnershipRow),
                nameof(SyncRunRow), nameof(YearReviewRow), nameof(MonthlyPlaytimeRow), nameof(WishlistReadRow),
            }.Order(),
            pointing);
    }

    private static RawSnapshotRow Answer(DateTimeOffset takenAt, Guid? account = null) => new()
    {
        Id = Guid.CreateVersion7(),
        Source = account is null ? "igdb" : "steam",
        Kind = account is null ? "games" : "owned-games",
        TakenAt = takenAt,
        RecordedAt = takenAt,
        LinkedAccountId = account,
        Complete = account is not null,
        Payload = "[]",
    };

    private static async Task<List<Guid>> IdsAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GamesDbContext>().RawSnapshots.AsNoTracking()
            .Select(s => s.Id).ToListAsync(TestContext.Current.CancellationToken);
    }
}
