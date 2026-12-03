using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Ports;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>Linking a Steam account ("Sign in through Steam"), the linked accounts, and unlinking one.
/// Steam is never called: a test plays the browser coming back from it, and Steam's word on the answer.</summary>
public sealed class SteamLinkTests
{
    private const string Start = "/api/v1/linked-accounts/steam/link";

    [Fact]
    public async Task The_linked_accounts_and_the_link_need_a_session()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();

        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await browser.GetAsync("/api/v1/linked-accounts", TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await browser.GetAsync(Start, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.Unauthorized, "not_signed_in"),
            await browser.DeleteAsync($"/api/v1/linked-accounts/{Guid.NewGuid()}", TestContext.Current.CancellationToken).RefusalAsync());

        await browser.RegisterAsync();
        Assert.Empty(await AccountsAsync(browser));
    }

    [Fact]
    public async Task A_steam_account_proven_at_steam_is_linked_to_the_account_that_asked()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        // The browser is sent to Steam's sign-in, told where to come back and for which site.
        var toSteam = await StartAsync(browser, "/library?sort=playtime");
        var asked = QueryHelpers.ParseQuery(toSteam.Query);
        Assert.Equal(FakeSteamSignIn.SignIn, toSteam.GetLeftPart(UriPartial.Path));
        Assert.Equal("checkid_setup", asked["openid.mode"]);
        Assert.Equal("http://localhost", asked["openid.realm"]);
        Assert.StartsWith("http://localhost" + Start + "/callback?state=", asked["openid.return_to"].ToString(), StringComparison.Ordinal);

        // Back from Steam: the answer is checked with Steam, then the account is linked.
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId)), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        Assert.Equal("/library?sort=playtime&steam_link=linked", back.Headers.Location!.OriginalString);
        Assert.Equal("check_authentication", Assert.Single(steam.Asked)["openid.mode"]);
        Assert.Empty(steam.Unexpected);
        Assert.Equal(FakeSteamSignIn.ClaimedId(SteamId), steam.Asked[0]["openid.claimed_id"]);

        var account = Assert.Single(await AccountsAsync(browser));
        Assert.Equal(("steam", SteamId), (account.GetProperty("source").GetString(), account.GetProperty("external_id").GetString()));
        Assert.Equal(JsonValueKind.Null, account.GetProperty("display_name").ValueKind);

        // No session is opened from Steam: the answer sets no cookie but the end of the exchange's own.
        Assert.DoesNotContain(back.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [], cookie => cookie.StartsWith("respawn_session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Linking_the_same_steam_account_again_changes_nothing()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        Assert.Equal("/?steam_link=linked", await LinkAsync(browser, SteamId));
        Assert.Equal("/?steam_link=linked", await LinkAsync(browser, SteamId));

        Assert.Single(await AccountsAsync(browser));
    }

    [Fact]
    public async Task A_steam_account_has_one_owner()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var first = app.Browser();
        using var second = app.Browser();
        await first.RegisterAsync();
        TestDatabase.OpenRegistration();
        await second.RegisterAsync("second@example.org", "Second");

        Assert.Equal("/?steam_link=linked", await LinkAsync(first, SteamId));
        Assert.Equal("/?steam_link=linked_elsewhere", await LinkAsync(second, SteamId));

        Assert.Empty(await AccountsAsync(second));
    }

    [Fact]
    public async Task An_answer_steam_does_not_confirm_links_nothing()
    {
        var steam = new FakeSteamSignIn { Confirms = false };
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        Assert.Equal("/?steam_link=failed", await LinkAsync(browser, SteamId));

        Assert.Single(steam.Asked);
        Assert.Empty(await AccountsAsync(browser));
    }

    [Theory]
    [InlineData("https://steamcommunity.com/openid/id/7656119000000000")]
    [InlineData("https://steamcommunity.com/openid/id/765611900000000011")]
    [InlineData("https://steamcommunity.com/openid/id/76561190000000001/")]
    [InlineData("https://steamcommunity.com/openid/id/76561190000000001?x=1")]
    [InlineData("https://steamcommunity.com.example.org/openid/id/76561190000000001")]
    [InlineData("https://example.org/openid/id/76561190000000001")]
    [InlineData("https://steamcommunity.com/id/76561190000000001")]
    [InlineData("76561190000000001")]
    public async Task Only_an_identifier_of_steam_is_a_steam_account(string claimedId)
    {
        // Steam confirms the answer here: the shape of what it proves is still checked.
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var toSteam = await StartAsync(browser);
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, claimedId), TestContext.Current.CancellationToken);

        Assert.Equal("/?steam_link=failed", back.Headers.Location!.OriginalString);
        Assert.Empty(await AccountsAsync(browser));
    }

    [Fact]
    public async Task A_visitor_who_gives_up_at_steam_comes_back_with_nothing_linked()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var toSteam = await StartAsync(browser, "/library");
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId), mode: "cancel"), TestContext.Current.CancellationToken);

        Assert.Equal("/library?steam_link=failed", back.Headers.Location!.OriginalString);
        Assert.Empty(steam.Asked);
        Assert.Empty(await AccountsAsync(browser));
    }

    [Fact]
    public async Task An_answer_only_counts_in_the_browser_that_asked()
    {
        // The same account in two browsers, and the address Steam sent the first back to, pasted into
        // the second: only the exchange's cookie tells them apart, and Steam is not even asked.
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var asker = app.Browser();
        using var other = app.Browser();
        await asker.RegisterAsync();
        Assert.Equal(HttpStatusCode.OK, await other.LoginAsync("first@example.org", TestApp.Password).StatusAsync());

        var toSteam = await StartAsync(asker);
        var back = await other.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId)), TestContext.Current.CancellationToken);

        Assert.Equal("/?steam_link=failed", back.Headers.Location!.OriginalString);
        Assert.Empty(steam.Asked);
        Assert.Empty(await AccountsAsync(asker));
    }

    [Fact]
    public async Task An_answer_counts_once()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();
        var toSteam = await StartAsync(browser);
        var comingBack = FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId));

        Assert.Equal("/?steam_link=linked", (await browser.GetAsync(comingBack, TestContext.Current.CancellationToken)).Headers.Location!.OriginalString);
        var mine = (await AccountsAsync(browser))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{mine}", TestContext.Current.CancellationToken).StatusAsync());

        // The same address again, in the same browser: the exchange is over.
        Assert.Equal("/?steam_link=failed", (await browser.GetAsync(comingBack, TestContext.Current.CancellationToken)).Headers.Location!.OriginalString);
        Assert.Empty(await AccountsAsync(browser));
    }

    [Fact]
    public async Task The_returns_from_steam_are_rate_limited()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync(new() { ["RESPAWN_AUTH_RATE_LIMIT"] = "2/minute" });
        using var browser = app.Browser();
        await browser.RegisterAsync();

        // Each return the exchange accepts asks Steam: a third one in the minute is not let through.
        var outcomes = new List<string>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var toSteam = await StartAsync(browser);
            var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId)), TestContext.Current.CancellationToken);
            outcomes.Add(back.Headers.Location!.OriginalString);
        }

        Assert.Equal(["/?steam_link=linked", "/?steam_link=linked", "/?steam_link=failed"], outcomes);
        Assert.Equal(2, steam.Asked.Count);
    }

    [Fact]
    public async Task An_answer_whose_signature_does_not_cover_the_account_links_nothing()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var toSteam = await StartAsync(browser);
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(
            toSteam, FakeSteamSignIn.ClaimedId(SteamId), signed: "signed,op_endpoint,return_to,response_nonce,assoc_handle"), TestContext.Current.CancellationToken);

        Assert.Equal("/?steam_link=failed", back.Headers.Location!.OriginalString);
        Assert.Empty(await AccountsAsync(browser));
    }

    [Theory]
    [InlineData("cross-site", HttpStatusCode.Forbidden)]
    [InlineData("same-site", HttpStatusCode.Forbidden)]
    [InlineData("same-origin", HttpStatusCode.Redirect)]
    [InlineData("none", HttpStatusCode.Redirect)]
    [InlineData(null, HttpStatusCode.Redirect)]
    public async Task A_link_is_only_started_from_the_apps_own_pages(string? from, HttpStatusCode expected)
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, Start);
        if (from is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", from);
        }

        var answer = await browser.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, answer.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
        {
            Assert.Equal("cross_site_request", (await answer.JsonAsync()).GetProperty("error").GetProperty("code").GetString());
            Assert.False(answer.Headers.Contains("Set-Cookie"));
        }
    }

    [Fact]
    public async Task The_exchanges_cookie_stays_on_the_way_back_and_out_of_scripts()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var cookie = Assert.Single((await browser.GetAsync(Start, TestContext.Current.CancellationToken)).Headers.GetValues("Set-Cookie")).ToLowerInvariant();

        Assert.Contains("path=/api/v1/linked-accounts/steam/link/callback", cookie, StringComparison.Ordinal);
        Assert.Contains("samesite=lax", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.Ordinal);
        // Over plain HTTP, as on localhost: a cookie for HTTPS only would never come back.
        Assert.DoesNotContain("secure", cookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_outcome_written_in_advance_is_not_the_one_that_comes_back()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var toSteam = await StartAsync(browser, "/library?steam_link=linked&sort=name#top");
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId), mode: "cancel"), TestContext.Current.CancellationToken);

        Assert.Equal("/library?sort=name&steam_link=failed#top", back.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task An_answer_with_a_state_that_is_not_the_apps_links_nothing()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var toSteam = await StartAsync(browser);
        var forged = new Uri(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId)));
        var state = QueryHelpers.ParseQuery(forged.Query)["state"].ToString();
        var back = await browser.GetAsync(forged.PathAndQuery.Replace(Uri.EscapeDataString(state), "forged", StringComparison.Ordinal), TestContext.Current.CancellationToken);

        Assert.EndsWith("steam_link=failed", back.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Empty(await AccountsAsync(browser));
    }

    [Fact]
    public async Task The_account_that_comes_back_must_be_the_one_that_asked()
    {
        // In the same browser, another account signed in while the first was at Steam.
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();
        var toSteam = await StartAsync(browser);

        await browser.PostAsync("/api/v1/auth/logout", null, TestContext.Current.CancellationToken);
        TestDatabase.OpenRegistration();
        await browser.RegisterAsync("second@example.org", "Second");
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId)), TestContext.Current.CancellationToken);

        Assert.Equal("/?steam_link=failed", back.Headers.Location!.OriginalString);
        Assert.Empty(await AccountsAsync(browser));

        // And with nobody signed in at all.
        var again = await StartAsync(browser);
        await browser.PostAsync("/api/v1/auth/logout", null, TestContext.Current.CancellationToken);
        back = await browser.GetAsync(FakeSteamSignIn.ComingBack(again, FakeSteamSignIn.ClaimedId(SteamId)), TestContext.Current.CancellationToken);
        Assert.Equal("/?steam_link=failed", back.Headers.Location!.OriginalString);
        // A Steam link never signs anyone in: no session is opened for the browser that came back.
        Assert.DoesNotContain(
            back.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            cookie => cookie.StartsWith("respawn_session=", StringComparison.Ordinal) && !cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).RefusalAsync());
        await using var scope = app.Services.CreateAsyncScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<GamesDbContext>().LinkedAccounts.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Steam_not_answering_at_the_return_sends_back_to_the_app_saying_so()
    {
        // Starting a link asks nothing of Steam; confirming its answer does.
        var steam = new FakeSteamSignIn { Unreachable = true };
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        var toSteam = await StartAsync(browser, "/library");
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId)), TestContext.Current.CancellationToken);

        Assert.Equal("/library?steam_link=unavailable", back.Headers.Location!.OriginalString);
        Assert.Empty(await AccountsAsync(browser));
    }

    [Fact]
    public async Task Behind_a_proxy_steam_sends_back_to_the_address_the_instance_is_reached_at()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync(new() { ["RESPAWN_PUBLIC_URL"] = "https://respawn.example.org" });
        // The exchange's cookie is for HTTPS only there: this browser carries cookies by hand.
        using var browser = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        var session = Cookies(await browser.RegisterAsync());

        var start = await SendAsync(browser, Start, session);
        var toSteam = start.Headers.Location!;
        Assert.Contains("secure", Assert.Single(start.Headers.GetValues("Set-Cookie")).ToLowerInvariant(), StringComparison.Ordinal);
        var asked = QueryHelpers.ParseQuery(toSteam.Query);
        Assert.Equal("https://respawn.example.org", asked["openid.realm"]);
        Assert.StartsWith("https://respawn.example.org" + Start + "/callback?state=", asked["openid.return_to"].ToString(), StringComparison.Ordinal);

        var comingBack = new Uri(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(SteamId)));
        var back = await SendAsync(browser, comingBack.PathAndQuery, session + "; " + Cookies(start));

        Assert.Equal("/?steam_link=linked", back.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("/library", "/library")]
    [InlineData("/games/half-life.2?tab=stats#top", "/games/half-life.2?tab=stats#top")]
    [InlineData("/", "/")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("library", "/")]
    [InlineData("//example.org", "/")]
    [InlineData("/\\example.org", "/")]
    [InlineData("/a\\b", "/")]
    [InlineData("https://example.org/", "/")]
    [InlineData("/a\tb", "/")]
    [InlineData("/a\r\nSet-Cookie: x=1", "/")]
    [InlineData("/api/v1/auth/logout", "/")]
    [InlineData("/API/v1/me", "/")]
    [InlineData("/api", "/")]
    [InlineData("/api?x=1", "/")]
    [InlineData("/healthz", "/")]
    [InlineData("/HEALTHZ#top", "/")]
    [InlineData("/docs", "/")]
    [InlineData("/docs/", "/")]
    [InlineData("/docs-of-the-front", "/docs-of-the-front")]
    [InlineData("/apis", "/apis")]
    [InlineData("/./api/v1/me", "/")]
    [InlineData("/library/../api/v1/me", "/")]
    [InlineData("/%61pi/v1/me", "/")]
    [InlineData("/library?q=a%20b&sort=..", "/library?q=a%20b&sort=..")]
    [InlineData("/caf\u00e9", "/")]
    [InlineData("/a\u2028b", "/")]
    [InlineData("/a b", "/")]
    public void Only_a_screen_of_the_app_is_come_back_to(string? asked, string expected) =>
        Assert.Equal(expected, SteamLink.ReturnPath(asked));

    [Fact]
    public void An_address_to_come_back_to_is_short() =>
        Assert.Equal(("/" + new string('a', 511), "/"), (SteamLink.ReturnPath("/" + new string('a', 511)), SteamLink.ReturnPath("/" + new string('a', 512))));

    [Theory]
    [InlineData("https://steamcommunity.com/openid/id/76561190000000001", "76561190000000001")]
    [InlineData("http://steamcommunity.com/openid/id/76561190000000001", "76561190000000001")]
    [InlineData("https://steamcommunity.com/openid/id/76561190000000001\n", null)]
    [InlineData(null, null)]
    public void A_claimed_identifier_gives_its_steam_id(string? claimedId, string? expected) =>
        Assert.Equal(expected, SteamLink.SteamId(claimedId));

    [Fact]
    public async Task Unlinking_forgets_everything_read_from_the_account_and_keeps_the_catalogue()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        using var other = app.Browser();
        await browser.RegisterAsync();
        TestDatabase.OpenRegistration();
        await other.RegisterAsync("second@example.org", "Second");
        await LinkAsync(browser, SteamId);
        await LinkAsync(other, "76561190000000002");
        var mine = (await AccountsAsync(browser))[0].GetProperty("id").GetGuid();
        var theirs = (await AccountsAsync(other))[0].GetProperty("id").GetGuid();
        await RecordAsync(app, mine, ("620", "Portal 2", 120), ("400", "Portal", 30));
        await RecordAsync(app, mine, ("620", "Portal 2", 180));
        await RecordAsync(app, theirs, ("620", "Portal 2", 45));

        // Not mine, or not there: the same answer, and nothing is touched.
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_linked_account"),
            await browser.DeleteAsync($"/api/v1/linked-accounts/{theirs}", TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_linked_account"),
            await browser.DeleteAsync($"/api/v1/linked-accounts/{Guid.NewGuid()}", TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(2, await TotalAsync(browser));

        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{mine}", TestContext.Current.CancellationToken).StatusAsync());

        Assert.Empty(await AccountsAsync(browser));
        Assert.Equal(0, await TotalAsync(browser));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
        // What was read from the other account is whole; the games are the instance's and stay.
        Assert.Equal(theirs, (await db.LinkedAccounts.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Id);
        Assert.Equal(theirs, (await db.RawSnapshots.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).LinkedAccountId);
        Assert.Equal(theirs, (await db.Ownerships.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).LinkedAccountId);
        Assert.Equal(1, await db.Observations.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal((2, 2), (await db.Games.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.StoreEntries.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
        Assert.Equal(1, await TotalAsync(other));

        // Linked again, it starts from nothing.
        Assert.Equal("/?steam_link=linked", await LinkAsync(browser, SteamId));
        Assert.NotEqual(mine, (await AccountsAsync(browser))[0].GetProperty("id").GetGuid());
        Assert.Equal(0, await TotalAsync(browser));
    }

    [Fact]
    public async Task The_description_says_how_accounts_are_linked_and_unlinked()
    {
        var steam = new FakeSteamSignIn();
        await using var app = await steam.StartAppAsync();
        using var browser = app.Browser();
        var api = await ApiDescription.ReadAsync(browser);

        Assert.Contains("200", api.Statuses("/api/v1/linked-accounts"));
        Assert.Equal(["204", "401", "403", "404"], api.Statuses("/api/v1/linked-accounts/{id}", "delete"));
        Assert.Equal(["302", "401", "403"], api.Statuses(Start));
        Assert.Equal(["return_to"], api.Parameters(Start));
        // Where Steam sends the browser back is the exchange's, not a route of the contract.
        Assert.DoesNotContain(api.Paths.EnumerateObject(), path => path.Name.Contains("callback", StringComparison.Ordinal));
    }

    /// <summary>Starts a link and gives the address at Steam the browser is sent to.</summary>
    private static async Task<Uri> StartAsync(HttpClient browser, string? returnTo = null)
    {
        var answer = await browser.GetAsync(returnTo is null ? Start : Start + "?return_to=" + Uri.EscapeDataString(returnTo));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
        return answer.Headers.Location!;
    }

    /// <summary>A whole link, Steam claiming this account: where the browser ends.</summary>
    private static async Task<string> LinkAsync(HttpClient browser, string steamId)
    {
        var toSteam = await StartAsync(browser);
        var back = await browser.GetAsync(FakeSteamSignIn.ComingBack(toSteam, FakeSteamSignIn.ClaimedId(steamId)));
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        return back.Headers.Location!.OriginalString;
    }

    private static async Task<JsonElement[]> AccountsAsync(HttpClient browser) =>
        [.. (await browser.GetAsync("/api/v1/linked-accounts").JsonAsync()).GetProperty("accounts").EnumerateArray()];

    private static async Task<int> TotalAsync(HttpClient browser) =>
        (await browser.GetAsync("/api/v1/library").JsonAsync()).GetProperty("total").GetInt32();

    private static async Task RecordAsync(TestApp app, Guid account, params (string Id, string Name, int Minutes)[] items)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var reading = new LibraryReading(
            "owned-games",
            DateTimeOffset.UtcNow.AddMinutes(-1),
            "{}",
            [.. items.Select(item => new OwnedItem(item.Id, item.Name, TimeSpan.FromMinutes(item.Minutes), null))]);
        await scope.ServiceProvider.GetRequiredService<ILibraryService>().RecordLibraryAsync(account, reading, default);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient browser, string address, string cookies)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Add("Cookie", cookies);
        return browser.SendAsync(request);
    }

    /// <summary>The cookies an answer sets, as a browser would send them back.</summary>
    private static string Cookies(HttpResponseMessage answer) =>
        string.Join("; ", answer.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0]));

    private static async Task<string> Cookies(Task<HttpResponseMessage> answer) => Cookies(await answer);
}
