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

    [Fact]
    public async Task An_invitation_reaches_a_provider_sign_in_held_by_the_browser_never_in_the_address()
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;

        // In the address, a token is not read: registration stays closed.
        using var addressed = app.Browser();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/oidc/test?return_to=%2F&invitation=" + Uri.EscapeDataString(token));
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        var start = await addressed.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Found, start.StatusCode);
        using var back = await addressed.GetAsync(new Uri(issuer.Authorize(start.Headers.Location!, [("sub", "addressed")])).PathAndQuery, TestContext.Current.CancellationToken);
        Assert.Equal("/?provider_sign_in=registration_closed", back.Landing());

        // Held, it is read by one start only, which takes it to the provider and away from the browser: that
        // start lets its newcomer in, and the next one carries none.
        using var held = app.Browser();
        using var hold = await held.PostAsJsonAsync("/api/v1/invitations/hold", new { token }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, hold.StatusCode);
        var cookie = Assert.Single(hold.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("respawn_invitation=", cookie, StringComparison.Ordinal);
        Assert.Contains("path=/api/v1/auth/oidc", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        var first = await held.StartAsync("/");
        Assert.Equal(HttpStatusCode.Found, first.StatusCode);
        using var firstBack = await held.GetAsync(new Uri(issuer.Authorize(first.Headers.Location!, [("sub", "held")])).PathAndQuery, TestContext.Current.CancellationToken);
        Assert.Equal("/", firstBack.Landing());
        var second = await held.StartAsync("/");
        using var secondBack = await held.GetAsync(new Uri(issuer.Authorize(second.Headers.Location!, [("sub", "second")])).PathAndQuery, TestContext.Current.CancellationToken);
        Assert.Equal("/?provider_sign_in=registration_closed", secondBack.Landing());
        Assert.Equal((HttpStatusCode.Conflict, "invitation_used"), await CheckAsync(admin, token));
    }

    [Fact]
    public async Task Over_https_the_held_invitation_is_this_hosts_alone()
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync(new() { ["RESPAWN_COOKIE_SECURE"] = "true" });
        // The test's browser speaks plain HTTP, and so keeps no Secure cookie: the session is sent by hand.
        using var admin = app.Browser();
        var session = (await admin.RegisterAsync()).Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        admin.DefaultRequestHeaders.Add("Cookie", session);
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;

        using var guest = app.Browser();
        using var hold = await guest.PostAsJsonAsync("/api/v1/invitations/hold", new { token }, TestContext.Current.CancellationToken);
        var set = Assert.Single(hold.Headers.GetValues("Set-Cookie"));

        // The prefix a browser enforces: from this host only, with Secure, for every path, no Domain.
        Assert.StartsWith("__Host-respawn_invitation=", set, StringComparison.Ordinal);
        Assert.Contains("; secure", set, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; path=/;", set + ";", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", set, StringComparison.OrdinalIgnoreCase);

        // Read under that name only, by the start that takes it to the provider and so takes it away: the
        // plain name, which a neighbouring host could set, is not read, and so not taken away either.
        async Task<string[]> StartWith(string cookie)
        {
            using var browser = app.Browser();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/oidc/test?return_to=%2F");
            request.Headers.Add("Sec-Fetch-Site", "same-origin");
            request.Headers.Add("Cookie", cookie);
            using var start = await browser.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Found, start.StatusCode);
            return [.. start.Headers.GetValues("Set-Cookie")];
        }

        Assert.DoesNotContain(await StartWith($"respawn_invitation={token}"), cookie => cookie.Contains("respawn_invitation", StringComparison.Ordinal));
        var taken = Assert.Single(await StartWith($"__Host-respawn_invitation={token}"), cookie => cookie.StartsWith("__Host-respawn_invitation=;", StringComparison.Ordinal));
        Assert.Contains("; secure", taken, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; path=/;", taken + ";", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_held_invitation_outlives_a_start_that_goes_nowhere()
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;

        using var guest = app.Browser();
        using var hold = await guest.PostAsJsonAsync("/api/v1/invitations/hold", new { token }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, hold.StatusCode);
        // Sent from another site's page, then to a provider the instance does not have: neither leaves.
        var crossSite = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/oidc/test?return_to=%2F");
        crossSite.Headers.Add("Sec-Fetch-Site", "cross-site");
        using var refused = await guest.SendAsync(crossSite, TestContext.Current.CancellationToken);
        Assert.Equal("/?provider_sign_in=failed", refused.Landing());
        Assert.Equal("/?provider_sign_in=failed", (await guest.StartAsync("/", provider: "unknown")).Landing());

        // The invitation is still held: the next start takes it to the provider, and it lets the guest in.
        var start = await guest.StartAsync("/");
        Assert.Equal(HttpStatusCode.Found, start.StatusCode);
        using var back = await guest.GetAsync(new Uri(issuer.Authorize(start.Headers.Location!, [("sub", "guest")])).PathAndQuery, TestContext.Current.CancellationToken);
        Assert.Equal("/", back.Landing());
        Assert.Equal((HttpStatusCode.Conflict, "invitation_used"), await CheckAsync(admin, token));
    }

    [Fact]
    public async Task Where_registration_lets_the_account_in_anyway_an_invitation_that_lets_nobody_in_changes_nothing()
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var used = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        using var first = app.Browser();
        await RegisterInvitedAsync(first, used, "first-guest@example.org");
        var valid = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        TestDatabase.OpenRegistration();

        // A used or unknown invitation, locally or through a provider: the account is created all the same.
        using var local = app.Browser();
        await RegisterInvitedAsync(local, used, "local@example.org");
        using var unknown = app.Browser();
        await RegisterInvitedAsync(unknown, "not-a-token", "unknown@example.org");
        using var provided = app.Browser();
        Assert.Equal("/", (await provided.SignInInvitedAsync(issuer, used, ("sub", "provided"))).Landing());
        Assert.Equal(HttpStatusCode.OK, (await provided.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);

        // A valid one is still used by the account it let in, and leaves the administrator's list.
        using var invited = app.Browser();
        await RegisterInvitedAsync(invited, valid, "invited@example.org");
        Assert.Equal((HttpStatusCode.Conflict, "invitation_used"), await CheckAsync(admin, valid));
        Assert.Empty((await admin.GetAsync(Invitations, TestContext.Current.CancellationToken).JsonAsync()).EnumerateArray());
    }

    [Fact]
    public async Task A_provider_that_creates_accounts_lets_someone_in_whatever_their_invitation_says()
    {
        var issuer = new FakeIssuer();
        var providers = """[{"name": "test", "issuer": "https://issuer.test", "client_id": "respawn-test", "create_accounts": true}]""";
        await using var app = await issuer.StartAppAsync(new() { ["RESPAWN_OIDC_PROVIDERS"] = providers });
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        using var first = app.Browser();
        await RegisterInvitedAsync(first, token, "first-guest@example.org");

        // Registration is closed, the invitation is used: the provider's own policy lets the account in.
        using var guest = app.Browser();
        Assert.Equal("/", (await guest.SignInInvitedAsync(issuer, token, ("sub", "guest"))).Landing());
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_upkeep_deletes_the_invitations_that_ended_and_keeps_who_was_let_in()
    {
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var expired = (await MakeAsync(admin)).GetProperty("id").GetGuid();
        var pending = (await MakeAsync(admin)).GetProperty("id").GetGuid();
        var usedToken = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        using var guest = app.Browser();
        await RegisterInvitedAsync(guest, usedToken, "guest@example.org");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database
                .ExecuteSqlAsync($"UPDATE accounts.invitations SET expires_at = now() - interval '31 days' WHERE id = {expired}", TestContext.Current.CancellationToken);
        }

        Assert.True(await UpkeepTests.UpkeepAsync(app));
        Assert.Equal(2, (await RowsAsync(app)).Count);
        Assert.DoesNotContain(expired, (await RowsAsync(app)).Select(row => row.Id));
        Assert.Contains(pending, (await RowsAsync(app)).Select(row => row.Id));

        // The account that made them gone (another administrator's, said here by hand: the first account
        // owns the default group and stays), the invitations stay, and the one used still says so.
        using var maker = app.Browser();
        await RegisterInvitedAsync(maker, (await MakeAsync(admin)).GetProperty("token").GetString()!, "maker@example.org");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database;
            await db.ExecuteSqlAsync(
                $"UPDATE accounts.invitations SET created_by = (SELECT id FROM accounts.users WHERE email = 'maker@example.org')",
                TestContext.Current.CancellationToken);
            await db.ExecuteSqlAsync(
                $"DELETE FROM accounts.invitations WHERE used_by = (SELECT id FROM accounts.users WHERE email = 'maker@example.org')",
                TestContext.Current.CancellationToken);
            await db.ExecuteSqlAsync($"DELETE FROM accounts.users WHERE email = 'maker@example.org'", TestContext.Current.CancellationToken);
        }

        var left = await RowsAsync(app);
        Assert.Equal(2, left.Count);
        Assert.All(left, row => Assert.Null(row.CreatedBy));
        Assert.Single(left, row => row.UsedBy is not null);

        // The account it let in gone too, the used one says nothing any more: deleted.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database
                .ExecuteSqlAsync($"DELETE FROM accounts.users WHERE email = 'guest@example.org'", TestContext.Current.CancellationToken);
        }

        Assert.True(await UpkeepTests.UpkeepAsync(app));
        Assert.Equal([pending], (await RowsAsync(app)).Select(row => row.Id));
    }

    [Fact]
    public async Task An_invitation_that_expired_lately_still_says_so_after_the_upkeep()
    {
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database
                .ExecuteSqlAsync($"UPDATE accounts.invitations SET expires_at = now() - interval '1 day'", TestContext.Current.CancellationToken);
        }

        // Kept a month past its end: whoever opens its link reads that it expired, not that it never was.
        Assert.True(await UpkeepTests.UpkeepAsync(app));
        using var guest = app.Browser();
        Assert.Equal((HttpStatusCode.Gone, "invitation_expired"), await CheckAsync(guest, token));
    }

    [Fact]
    public async Task A_held_text_that_is_no_invitation_says_nothing_of_an_address()
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync("owner@example.org");

        // Registration is closed and anyone may hold any text: it is refused for what it is, whether or
        // not the identity's verified e-mail is an account's.
        using var known = app.Browser();
        Assert.Equal(
            "/?provider_sign_in=invitation_unknown",
            (await known.SignInInvitedAsync(issuer, "not-a-token", ("sub", "known"), ("email", "owner@example.org"))).Landing());
        using var stranger = app.Browser();
        Assert.Equal(
            "/?provider_sign_in=invitation_unknown",
            (await stranger.SignInInvitedAsync(issuer, "not-a-token", ("sub", "stranger"), ("email", "stranger@example.org"))).Landing());

        // A real one still says that the address is an account's: the invitation was given to its owner.
        var token = (await MakeAsync(admin)).GetProperty("token").GetString()!;
        using var invited = app.Browser();
        Assert.Equal(
            "/?provider_sign_in=link_provider_first",
            (await invited.SignInInvitedAsync(issuer, token, ("sub", "invited"), ("email", "owner@example.org"))).Landing());
        Assert.Equal(HttpStatusCode.OK, (await invited.PostAsJsonAsync(Check, new { token }, TestContext.Current.CancellationToken)).StatusCode);
    }

    private static async Task<List<InvitationRow>> RowsAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Invitations.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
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
