using Microsoft.Extensions.DependencyInjection;
using Respawn.Accounts.Contracts;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>The contract another module asks Accounts through: who shares what with a viewer.</summary>
public sealed class SharesContractTests
{
    [Fact]
    public async Task A_viewer_sees_who_shares_a_scope_with_it_and_never_itself()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        var viewer = await IdAsync(first.RegisterAsync());
        TestDatabase.OpenRegistration();
        using var second = app.Browser();
        var sharer = await IdAsync(second.RegisterAsync("second@example.org", "Second"));
        using var third = app.Browser();
        await third.RegisterAsync("third@example.org", "Third");

        Assert.Empty(await WhoSharesAsync(app, viewer, SharedScope.Library));

        await second.PutAsync("/api/v1/me/shares/library", null, TestContext.Current.CancellationToken);
        await first.PutAsync("/api/v1/me/shares/library", null, TestContext.Current.CancellationToken);
        await third.PutAsync("/api/v1/me/shares/activity", null, TestContext.Current.CancellationToken);

        Assert.Equal([new Sharer(sharer, "Second")], await WhoSharesAsync(app, viewer, SharedScope.Library));
        Assert.Empty(await WhoSharesAsync(app, viewer, SharedScope.Opinions));
        Assert.Equal(["Third"], (await WhoSharesAsync(app, viewer, SharedScope.Activity)).Select(each => each.DisplayName));
        Assert.Equal(["First"], (await WhoSharesAsync(app, sharer, SharedScope.Library)).Select(each => each.DisplayName));

        await second.DeleteAsync("/api/v1/me/shares/library", TestContext.Current.CancellationToken);
        Assert.Empty(await WhoSharesAsync(app, viewer, SharedScope.Library));
    }

    [Fact]
    public async Task An_account_in_no_group_sees_nobody()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        await first.RegisterAsync();
        await first.PutAsync("/api/v1/me/shares/library", null, TestContext.Current.CancellationToken);

        Assert.Empty(await WhoSharesAsync(app, Guid.NewGuid(), SharedScope.Library));
    }

    private static async Task<Guid> IdAsync(Task<HttpResponseMessage> registered) =>
        (await (await registered).JsonAsync()).GetProperty("id").GetGuid();

    private static async Task<IReadOnlyList<Sharer>> WhoSharesAsync(TestApp app, Guid viewer, SharedScope scope)
    {
        await using var scopeOfServices = app.Services.CreateAsyncScope();
        return await scopeOfServices.ServiceProvider.GetRequiredService<IShares>().WhoSharesAsync(viewer, scope, TestContext.Current.CancellationToken);
    }
}
