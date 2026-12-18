using System.Net;
using System.Text.Json;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>What an account shares with its group, and the question asked when someone joins.</summary>
public sealed class SharesTests
{
    private const string Shares = "/api/v1/me/shares";

    [Fact]
    public async Task Everything_is_private_at_first()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var shares = await GetAsync(browser);

        Assert.Equal(["library", "opinions", "activity"], Scopes(shares).Select(each => each.Scope));
        Assert.All(Scopes(shares), each => Assert.False(each.Shared));
        Assert.All(Scopes(shares), each => Assert.Equal(JsonValueKind.Null, each.Since.ValueKind));
        var group = shares.GetProperty("group");
        Assert.Equal("Everyone", group.GetProperty("name").GetString());
        Assert.True(group.GetProperty("is_default").GetBoolean());
        Assert.Empty(group.GetProperty("members").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, shares.GetProperty("ask_to_share").ValueKind);
    }

    [Fact]
    public async Task A_scope_is_shared_then_private_again_and_sharing_twice_keeps_when_it_started()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var shared = await SendAsync(browser, HttpMethod.Put, "library");
        var library = Scopes(shared).Single(each => each.Scope == "library");
        Assert.True(library.Shared);
        var since = library.Since.GetDateTimeOffset();
        Assert.All(Scopes(shared).Where(each => each.Scope != "library"), each => Assert.False(each.Shared));

        var again = await SendAsync(browser, HttpMethod.Put, "library");
        Assert.Equal(since, Scopes(again).Single(each => each.Scope == "library").Since.GetDateTimeOffset());
        Assert.Equal(since, Scopes(await GetAsync(browser)).Single(each => each.Scope == "library").Since.GetDateTimeOffset());

        await SendAsync(browser, HttpMethod.Put, "activity");
        var unshared = await SendAsync(browser, HttpMethod.Delete, "library");
        Assert.False(Scopes(unshared).Single(each => each.Scope == "library").Shared);
        Assert.True(Scopes(unshared).Single(each => each.Scope == "activity").Shared);

        // Private already: nothing to do, and no refusal.
        Assert.False(Scopes(await SendAsync(browser, HttpMethod.Delete, "library")).Single(each => each.Scope == "library").Shared);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task An_unknown_scope_is_refused(string method)
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        using var answer = await browser.SendAsync(new HttpRequestMessage(new HttpMethod(method), Shares + "/email"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        Assert.Equal("unknown_scope", (await answer.JsonAsync()).GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_routes_want_a_session()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(Shares, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PutAsync(Shares + "/library", null, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync(Shares + "/prompt", null, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_group_lists_the_other_members_by_display_name_only()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        await first.RegisterAsync();
        TestDatabase.OpenRegistration();
        using var second = app.Browser();
        await second.RegisterAsync("second@example.org", "Second");

        var seen = await GetAsync(first);

        Assert.Equal(["Second"], seen.GetProperty("group").GetProperty("members").EnumerateArray().Select(each => each.GetString()));
        Assert.DoesNotContain("second@example.org", seen.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(["First"], (await GetAsync(second)).GetProperty("group").GetProperty("members").EnumerateArray().Select(each => each.GetString()));
    }

    [Fact]
    public async Task Someone_joining_asks_those_already_there_once()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        await first.RegisterAsync();
        TestDatabase.OpenRegistration();
        using var second = app.Browser();
        await second.RegisterAsync("second@example.org", "Second");

        Assert.Equal("Second", (await GetAsync(first)).GetProperty("ask_to_share").GetProperty("new_member").GetString());
        // The newcomer found the others there: nobody joined after it.
        Assert.Equal(JsonValueKind.Null, (await GetAsync(second)).GetProperty("ask_to_share").ValueKind);

        using var answer = await first.PostAsync(Shares + "/prompt", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await answer.JsonAsync()).GetProperty("ask_to_share").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await GetAsync(first)).GetProperty("ask_to_share").ValueKind);
        Assert.All(Scopes(await GetAsync(first)), each => Assert.False(each.Shared));

        // Asked again for a newcomer after the answer, the latest one named.
        using var third = app.Browser();
        await third.RegisterAsync("third@example.org", "Third");
        Assert.Equal("Third", (await GetAsync(first)).GetProperty("ask_to_share").GetProperty("new_member").GetString());
        Assert.Equal("Third", (await GetAsync(second)).GetProperty("ask_to_share").GetProperty("new_member").GetString());
    }

    [Fact]
    public async Task Sharing_the_library_ends_the_question_and_only_the_library_does()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        await first.RegisterAsync();
        TestDatabase.OpenRegistration();
        using var second = app.Browser();
        await second.RegisterAsync("second@example.org", "Second");

        Assert.NotEqual(JsonValueKind.Null, (await SendAsync(first, HttpMethod.Put, "activity")).GetProperty("ask_to_share").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await SendAsync(first, HttpMethod.Put, "library")).GetProperty("ask_to_share").ValueKind);

        // Made private again later, the question comes back only for someone new.
        Assert.Equal(JsonValueKind.Null, (await SendAsync(first, HttpMethod.Delete, "library")).GetProperty("ask_to_share").ValueKind);
    }

    [Fact]
    public async Task An_account_missing_from_the_group_still_shares_and_is_back_in_it_at_the_next_upkeep()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        await first.RegisterAsync();
        TestDatabase.OpenRegistration();
        using var second = app.Browser();
        await second.RegisterAsync("second@example.org", "Second");
        TestDatabase.Run("DELETE FROM accounts.group_memberships");

        Assert.True(Scopes(await SendAsync(second, HttpMethod.Put, "library")).Single(each => each.Scope == "library").Shared);
        Assert.Empty((await GetAsync(first)).GetProperty("group").GetProperty("members").EnumerateArray());

        Assert.True(await UpkeepTests.UpkeepAsync(app));
        Assert.Equal(["Second"], (await GetAsync(first)).GetProperty("group").GetProperty("members").EnumerateArray().Select(member => member.GetString()));
        Assert.True(Scopes(await GetAsync(second)).Single(each => each.Scope == "library").Shared);
    }

    [Fact]
    public async Task A_share_made_while_the_default_group_is_missing_brings_the_group_back_and_is_kept()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();
        TestDatabase.Run("DELETE FROM accounts.groups");

        var shares = await SendAsync(browser, HttpMethod.Put, "library");

        Assert.True(Scopes(shares).Single(each => each.Scope == "library").Shared);
        Assert.Equal("Everyone", shares.GetProperty("group").GetProperty("name").GetString());
        Assert.True(await UpkeepTests.UpkeepAsync(app));
        Assert.True(Scopes(await GetAsync(browser)).Single(each => each.Scope == "library").Shared);
    }

    private static async Task<JsonElement> GetAsync(HttpClient browser)
    {
        using var answer = await browser.GetAsync(Shares, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return await answer.JsonAsync();
    }

    private static async Task<JsonElement> SendAsync(HttpClient browser, HttpMethod method, string scope)
    {
        using var answer = await browser.SendAsync(new HttpRequestMessage(method, Shares + "/" + scope), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return await answer.JsonAsync();
    }

    private static IEnumerable<(string Scope, bool Shared, JsonElement Since)> Scopes(JsonElement shares) =>
        shares.GetProperty("scopes").EnumerateArray()
            .Select(each => (each.GetProperty("scope").GetString()!, each.GetProperty("shared").GetBoolean(), each.GetProperty("since")));
}
