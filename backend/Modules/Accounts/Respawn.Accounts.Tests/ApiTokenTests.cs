using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>Tokens of the public API: made, listed and revoked with a session, they read for their account and do
/// nothing else.</summary>
public sealed class ApiTokenTests
{
    private const string Tokens = "/api/v1/me/tokens";

    [Fact]
    public async Task A_token_is_made_with_a_session_told_once_and_listed_without_its_secret()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();

        var made = await owner.PostAsJsonAsync(Tokens, new { name = "  Home server  ", expires_in_days = 30 }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        var answer = await made.JsonAsync();
        var secret = answer.GetProperty("secret").GetString()!;
        Assert.StartsWith("rsp_", secret, StringComparison.Ordinal);
        var token = answer.GetProperty("token");
        Assert.Equal("Home server", token.GetProperty("name").GetString());
        Assert.Equal("rsp_…" + secret[^4..], token.GetProperty("hint").GetString());
        var expires = token.GetProperty("expires_at").GetDateTimeOffset() - token.GetProperty("created_at").GetDateTimeOffset();
        Assert.Equal(TimeSpan.FromDays(30), expires);
        Assert.Equal(JsonValueKind.Null, token.GetProperty("last_used_at").ValueKind);

        var forever = await owner.PostAsJsonAsync(Tokens, new { name = "Forever" }, TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(JsonValueKind.Null, forever.GetProperty("token").GetProperty("expires_at").ValueKind);

        var listed = await owner.GetAsync(Tokens, TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal(["Forever", "Home server"], Names(listed));
        Assert.DoesNotContain(secret, listed.GetRawText(), StringComparison.Ordinal);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var rows = await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().ApiTokens.ToListAsync(TestContext.Current.CancellationToken);
            Assert.DoesNotContain(rows, row => row.TokenHash.Contains(secret[4..], StringComparison.Ordinal));
        }

        TestDatabase.OpenRegistration();
        using var other = app.Browser();
        await other.RegisterAsync("second@example.org", "Second");
        Assert.Empty(Names(await other.GetAsync(Tokens, TestContext.Current.CancellationToken).JsonAsync()));
        var id = token.GetProperty("id").GetGuid();
        Assert.Equal((HttpStatusCode.NotFound, "unknown_token"), await other.DeleteAsync($"{Tokens}/{id}", TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Theory]
    [InlineData("", 30)]
    [InlineData("   ", 30)]
    [InlineData("Line\nbreak", 30)]
    [InlineData("Fine", 7)]
    [InlineData("Fine", 0)]
    public async Task A_token_s_name_and_lifetime_are_checked(string name, int days)
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();
        Assert.Equal(
            (HttpStatusCode.UnprocessableEntity, "invalid_request"),
            await owner.PostAsJsonAsync(Tokens, new { name, expires_in_days = days }, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.UnprocessableEntity, "invalid_request"),
            await owner.PostAsJsonAsync(Tokens, new { name = new string('a', 101) }, TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task An_account_has_twenty_tokens_at_most()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();
        for (var each = 0; each < 20; each++)
        {
            Assert.Equal(HttpStatusCode.Created, await owner.PostAsJsonAsync(Tokens, new { name = $"Token {each}" }, TestContext.Current.CancellationToken).StatusAsync());
        }

        Assert.Equal(
            (HttpStatusCode.Conflict, "too_many_tokens"),
            await owner.PostAsJsonAsync(Tokens, new { name = "One more" }, TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task A_token_reads_for_its_account_and_writes_nothing()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();
        var secret = await MakeAsync(owner, "Script");
        using var script = Script(app, secret);

        var me = await script.GetAsync("/api/v1/me", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("first@example.org", (await me.JsonAsync()).GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.OK, await script.GetAsync("/api/v1/library", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.OK, await script.GetAsync("/api/v1/me/shares", TestContext.Current.CancellationToken).StatusAsync());

        Assert.Equal(
            (HttpStatusCode.Forbidden, "read_only_token"),
            await script.PutAsJsonAsync("/api/v1/me/display-name", new { display_name = "Taken" }, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.Forbidden, "read_only_token"),
            await script.PostAsJsonAsync(Tokens, new { name = "Another" }, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Forbidden, "read_only_token"), await script.GetAsync(Tokens, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Forbidden, "read_only_token"), await script.GetAsync("/api/v1/linked-accounts/steam/link", TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Forbidden, "read_only_token"), await script.DeleteAsync("/api/v1/me/other-sessions", TestContext.Current.CancellationToken).RefusalAsync());

        // Never as an administrator, though the first account is one.
        Assert.Equal(HttpStatusCode.OK, await owner.GetAsync("/api/v1/instance/invitations", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal((HttpStatusCode.Forbidden, "forbidden"), await script.GetAsync("/api/v1/instance/invitations", TestContext.Current.CancellationToken).RefusalAsync());

        var token = Assert.Single((await owner.GetAsync(Tokens, TestContext.Current.CancellationToken).JsonAsync()).GetProperty("tokens").EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, token.GetProperty("last_used_at").ValueKind);
    }

    [Fact]
    public async Task A_request_with_a_token_is_the_token_s_whatever_cookie_it_carries()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();
        var secret = await MakeAsync(owner, "Script");

        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/me/display-name") { Content = JsonContent.Create(new { display_name = "Taken" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        Assert.Equal((HttpStatusCode.Forbidden, "read_only_token"), await owner.SendAsync(request, TestContext.Current.CancellationToken).RefusalAsync());

        using var wrong = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "rsp_" + new string('x', 43));
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await owner.SendAsync(wrong, TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Theory]
    [InlineData("rsp_unknown")]
    [InlineData("not-a-token")]
    [InlineData("")]
    public async Task A_token_that_is_none_signs_nobody_in(string secret)
    {
        await using var app = await TestApp.StartAsync();
        using var script = Script(app, secret);
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await script.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task A_token_revoked_or_expired_reads_no_more_and_the_schedule_deletes_the_expired()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();
        var revoked = await MakeAsync(owner, "Revoked");
        var expired = await MakeAsync(owner, "Expired", 30);
        var kept = await MakeAsync(owner, "Kept");

        var listed = (await owner.GetAsync(Tokens, TestContext.Current.CancellationToken).JsonAsync()).GetProperty("tokens").EnumerateArray().ToList();
        var revokedId = listed.Single(token => token.GetProperty("name").GetString() == "Revoked").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, await owner.DeleteAsync($"{Tokens}/{revokedId}", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_token"), await owner.DeleteAsync($"{Tokens}/{revokedId}", TestContext.Current.CancellationToken).RefusalAsync());

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
            await db.ApiTokens.Where(token => token.Name == "Expired")
                .ExecuteUpdateAsync(set => set.SetProperty(token => token.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), TestContext.Current.CancellationToken);
        }

        using (var script = Script(app, revoked))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await script.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        }

        using (var script = Script(app, expired))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await script.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        }

        using (var script = Script(app, kept))
        {
            Assert.Equal(HttpStatusCode.OK, await script.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        }

        Assert.Equal(["Kept"], Names(await owner.GetAsync(Tokens, TestContext.Current.CancellationToken).JsonAsync()));
        Assert.True(await UpkeepTests.UpkeepAsync(app));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.Equal(["Kept"], await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().ApiTokens.Select(token => token.Name).ToListAsync(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task A_new_password_or_signing_out_everywhere_else_revokes_every_token()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();

        var beforePassword = await MakeAsync(owner, "Before the password");
        var change = new { current_password = TestApp.Password, new_password = "another horse battery" };
        Assert.Equal(HttpStatusCode.NoContent, await owner.PutAsJsonAsync("/api/v1/me/password", change, TestContext.Current.CancellationToken).StatusAsync());
        using (var script = Script(app, beforePassword))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await script.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        }

        var beforeSignOut = await MakeAsync(owner, "Before signing out elsewhere");
        Assert.Equal(HttpStatusCode.OK, await owner.DeleteAsync("/api/v1/me/other-sessions", TestContext.Current.CancellationToken).StatusAsync());
        using (var script = Script(app, beforeSignOut))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await script.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        }

        Assert.Empty(Names(await owner.GetAsync(Tokens, TestContext.Current.CancellationToken).JsonAsync()));
    }

    [Fact]
    public async Task The_routes_are_described()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        var api = await ApiDescription.ReadAsync(browser);
        Assert.Equal(["200", "401", "403"], api.Statuses(Tokens));
        Assert.Equal(["201", "401", "403", "409", "422"], api.Statuses(Tokens, "post"));
        Assert.Equal(["204", "401", "403", "404"], api.Statuses(Tokens + "/{id}", "delete"));
        Assert.Equal(["tokens"], api.Fields("ApiTokensResponse"));
        Assert.Equal(["id", "name", "hint", "created_at", "expires_at", "last_used_at"], api.Fields("ApiTokenResponse"));
        Assert.Equal(["token", "secret"], api.Fields("NewApiTokenResponse"));
        Assert.Equal(["name", "expires_in_days"], api.Fields("ApiTokenRequest"));
    }

    private static async Task<string> MakeAsync(HttpClient owner, string name, int? days = null) =>
        (await owner.PostAsJsonAsync(Tokens, new { name, expires_in_days = days }).JsonAsync()).GetProperty("secret").GetString()!;

    /// <summary>A client with no cookie, that sends the token.</summary>
    private static HttpClient Script(TestApp app, string secret)
    {
        var client = app.Browser();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + secret);
        return client;
    }

    private static string[] Names(JsonElement listed) =>
        [.. listed.GetProperty("tokens").EnumerateArray().Select(token => token.GetProperty("name").GetString() ?? "")];
}
