using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Accounts.Tests.Support;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>Invitations: an administrator lets one person in while registration is closed.</summary>
public sealed class InvitationsTests
{
    private const string Invitations = "/api/v1/instance/invitations";
    private const string Check = "/api/v1/invitations/check";

    [Fact]
    public async Task An_administrator_makes_lists_and_takes_back_invitations()
    {
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();

        var made = await MakeAsync(admin);
        var token = made.GetProperty("token").GetString()!;
        Assert.True(token.Length >= 40);
        var expires = made.GetProperty("expires_at").GetDateTimeOffset();
        Assert.Equal(TimeSpan.FromDays(7), expires - made.GetProperty("created_at").GetDateTimeOffset());

        var pending = await admin.GetAsync(Invitations, TestContext.Current.CancellationToken).JsonAsync();
        var listed = Assert.Single(pending.EnumerateArray());
        Assert.Equal(made.GetProperty("id").GetGuid(), listed.GetProperty("id").GetGuid());
        Assert.False(listed.TryGetProperty("token", out _));
        Assert.DoesNotContain(token, pending.GetRawText(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Invitations}/{made.GetProperty("id").GetGuid()}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Empty((await admin.GetAsync(Invitations, TestContext.Current.CancellationToken).JsonAsync()).EnumerateArray());
        Assert.Equal((HttpStatusCode.NotFound, "invitation_unknown"), await CheckAsync(admin, token));
        Assert.Equal(
            (HttpStatusCode.NotFound, "invitation_unknown"),
            await admin.DeleteAsync($"{Invitations}/{made.GetProperty("id").GetGuid()}", TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task Only_an_administrator_may_handle_them()
    {
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        using var member = app.Browser();
        await RegisterInvitedAsync(member, token, "member@example.org");

        Assert.Equal((HttpStatusCode.Forbidden, "forbidden"), await member.PostAsync(Invitations, null, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Forbidden, "forbidden"), await member.GetAsync(Invitations, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Forbidden, "forbidden"), await member.DeleteAsync($"{Invitations}/{Guid.NewGuid()}", TestContext.Current.CancellationToken).RefusalAsync());
        using var stranger = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync(Invitations, null, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task An_invitation_lets_one_person_in_while_registration_is_closed_once()
    {
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var made = await MakeAsync(admin);
        var token = made.GetProperty("token").GetString()!;

        using var guest = app.Browser();
        Assert.Equal((HttpStatusCode.Forbidden, "registration_closed"), await guest.RegisterAsync("guest@example.org", "Guest").RefusalAsync());
        using var checkedOnce = await guest.PostAsJsonAsync(Check, new { token }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, checkedOnce.StatusCode);
        Assert.Equal(made.GetProperty("expires_at").GetDateTimeOffset(), (await checkedOnce.JsonAsync()).GetProperty("expires_at").GetDateTimeOffset());

        var account = await RegisterInvitedAsync(guest, token, "guest@example.org");
        Assert.False(account.GetProperty("is_admin").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
        // In the group with everyone else, as any account.
        Assert.Equal(["First"], (await guest.GetAsync("/api/v1/me/shares", TestContext.Current.CancellationToken).JsonAsync())
            .GetProperty("group").GetProperty("members").EnumerateArray().Select(each => each.GetString()));

        Assert.Equal((HttpStatusCode.Conflict, "invitation_used"), await CheckAsync(guest, token));
        Assert.Empty((await admin.GetAsync(Invitations, TestContext.Current.CancellationToken).JsonAsync()).EnumerateArray());
        using var second = app.Browser();
        Assert.Equal(
            (HttpStatusCode.Conflict, "invitation_used"),
            await second.PostAsJsonAsync("/api/v1/auth/register", Body("other@example.org", token), TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Unauthorized, "invalid_credentials"), await second.LoginAsync("other@example.org", TestApp.Password).RefusalAsync());
        // A used invitation is not taken back.
        Assert.Equal(
            (HttpStatusCode.NotFound, "invitation_unknown"),
            await admin.DeleteAsync($"{Invitations}/{made.GetProperty("id").GetGuid()}", TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task An_expired_or_unknown_invitation_lets_nobody_in()
    {
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database
                .ExecuteSqlAsync($"UPDATE accounts.invitations SET expires_at = now() - interval '1 minute'", TestContext.Current.CancellationToken);
        }

        using var guest = app.Browser();
        Assert.Equal((HttpStatusCode.Gone, "invitation_expired"), await CheckAsync(guest, token));
        Assert.Equal(
            (HttpStatusCode.Gone, "invitation_expired"),
            await guest.PostAsJsonAsync("/api/v1/auth/register", Body("guest@example.org", token), TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Empty((await admin.GetAsync(Invitations, TestContext.Current.CancellationToken).JsonAsync()).EnumerateArray());

        Assert.Equal((HttpStatusCode.NotFound, "invitation_unknown"), await CheckAsync(guest, "not-a-token"));
        Assert.Equal(
            (HttpStatusCode.NotFound, "invitation_unknown"),
            await guest.PostAsJsonAsync("/api/v1/auth/register", Body("guest@example.org", "not-a-token"), TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.Unauthorized, "invalid_credentials"), await guest.LoginAsync("guest@example.org", TestApp.Password).RefusalAsync());
    }

    [Fact]
    public async Task An_address_already_used_leaves_the_invitation_unused()
    {
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;

        using var guest = app.Browser();
        Assert.Equal(
            (HttpStatusCode.Conflict, "account_exists"),
            await guest.PostAsJsonAsync("/api/v1/auth/register", Body("first@example.org", token), TestContext.Current.CancellationToken).RefusalAsync());

        Assert.Equal(HttpStatusCode.OK, (await guest.PostAsJsonAsync(Check, new { token }, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task An_invitation_lets_someone_in_through_a_provider_and_is_left_unused_by_an_account_that_exists()
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;

        // Registration is closed: the invitation creates the account, and is used by it.
        using var known = app.Browser();
        Assert.Equal("/", (await known.SignInInvitedAsync(issuer, token, ("sub", "known"), ("email", "known@example.org"))).Landing());
        Assert.Equal(HttpStatusCode.OK, (await known.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, "invitation_used"), await CheckAsync(admin, token));

        // Someone with an account already signs in to it: another invitation stays for whom it was meant.
        var second = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        using var again = app.Browser();
        Assert.Equal("/", (await again.SignInInvitedAsync(issuer, second, ("sub", "known"), ("email", "known@example.org"))).Landing());
        Assert.Equal(HttpStatusCode.OK, (await again.PostAsJsonAsync(Check, new { token = second }, TestContext.Current.CancellationToken)).StatusCode);

        // A used invitation through a provider: turned away, nothing created.
        using var stranger = app.Browser();
        Assert.Equal("/?provider_sign_in=invitation_used", (await stranger.SignInInvitedAsync(issuer, token, ("sub", "stranger"), ("email", "stranger@example.org"))).Landing());
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
    }

    private static async Task<JsonElement> MakeAsync(HttpClient admin)
    {
        using var made = await admin.PostAsync(Invitations, null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        return await made.JsonAsync();
    }

    private static async Task<JsonElement> RegisterInvitedAsync(HttpClient browser, string token, string email)
    {
        using var registered = await browser.PostAsJsonAsync("/api/v1/auth/register", Body(email, token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        return await registered.JsonAsync();
    }

    private static Task<(HttpStatusCode Status, string? Code)> CheckAsync(HttpClient browser, string token) =>
        browser.PostAsJsonAsync(Check, new { token }, TestContext.Current.CancellationToken).RefusalAsync();

    private static object Body(string email, string invitation) =>
        new { email, display_name = "Guest", password = TestApp.Password, invitation };
}
