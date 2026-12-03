using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Respawn.Accounts.Api;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>What the module does on a schedule rather than at each sign-in.</summary>
public sealed class UpkeepTests
{
    [Fact]
    public async Task Expired_sessions_are_deleted_by_the_schedule_not_by_a_sign_in()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        var account = (await browser.RegisterAsync().JsonAsync()).GetProperty("id").GetGuid();
        var expired = Guid.CreateVersion7();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
            db.Sessions.Add(new Session
            {
                Id = expired,
                UserId = account,
                TokenHash = new string('0', 64),
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-40),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-10),
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // A sign-in reads no other session than its own: the expired one stays until the schedule's turn.
        using var other = app.Browser();
        Assert.Equal(HttpStatusCode.OK, await other.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        Assert.Contains(expired, await SessionsAsync(app));

        Assert.True(await UpkeepAsync(app));
        var left = await SessionsAsync(app);
        Assert.DoesNotContain(expired, left);
        Assert.Equal(2, left.Count);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Without_a_database_the_schedule_says_its_trouble_once_and_the_app_goes_on()
    {
        await using var app = TestApp.Offline();
        using var browser = app.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/healthz", TestContext.Current.CancellationToken)).StatusCode);

        Assert.False(await UpkeepAsync(app));
        Assert.False(await UpkeepAsync(app));

        Assert.Equal(1, app.Logs.Count("accounts upkeep: did not end"));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/healthz", TestContext.Current.CancellationToken)).StatusCode);
    }

    internal static Task<bool> UpkeepAsync(TestApp app) =>
        Assert.Single(app.Services.GetServices<IHostedService>().OfType<AccountsUpkeep>()).TurnAsync(CancellationToken.None);

    private static async Task<List<Guid>> SessionsAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Sessions.Select(s => s.Id).ToListAsync();
    }
}
