using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Accounts.Infrastructure.Identity;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Accounts.Infrastructure.Persistence.Migrations;
using Respawn.Accounts.Tests.Support;
using Respawn.Testing;
using Sodium;

namespace Respawn.Accounts.Tests;

/// <summary>Local accounts: registration, sign-in, lockout, sign-out.</summary>
public sealed class AccountsTests
{
    private const string Login = "/api/v1/auth/login";

    private const string OwnPassword = "/api/v1/me/password";

    private const string NewPassword = "a new password, chosen since";

    [Fact]
    public async Task The_first_account_is_administrator_and_signed_in()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        var config = await browser.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).JsonAsync();
        Assert.True(config.GetProperty("registration_open").GetBoolean());
        Assert.True(config.GetProperty("first_account").GetBoolean());
        Assert.Equal(12, config.GetProperty("password_min_length").GetInt32());

        var response = await browser.RegisterAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var registered = await response.JsonAsync();
        Assert.True(registered.GetProperty("is_admin").GetBoolean());
        Assert.True(registered.GetProperty("has_password").GetBoolean());
        Assert.Contains("httponly", string.Join(';', response.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
        var me = await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal("first@example.org", me.GetProperty("email").GetString());
        Assert.Equal("First", me.GetProperty("display_name").GetString());
        Assert.True(me.GetProperty("has_password").GetBoolean());
    }

    [Fact]
    public async Task Registration_closes_after_the_first_account()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        await first.RegisterAsync();

        using var second = app.Browser();
        var config = await second.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).JsonAsync();
        Assert.False(config.GetProperty("registration_open").GetBoolean());
        Assert.False(config.GetProperty("first_account").GetBoolean());
        Assert.Equal(
            (HttpStatusCode.Forbidden, "registration_closed"),
            await second.RegisterAsync("second@example.org", "Second").RefusalAsync());
    }

    [Fact]
    public async Task A_weak_password_and_a_bad_email_are_refused()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        const string register = "/api/v1/auth/register";

        var weak = browser.PostAsJsonAsync(register, new { email = "a@example.org", display_name = "A", password = "short" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "weak_password"), await weak.RefusalAsync());

        var bad = browser.PostAsJsonAsync(register, new { email = "not-an-email", display_name = "A", password = TestApp.Password }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid_email"), await bad.RefusalAsync());

        var missing = await browser.PostAsJsonAsync(register, new { email = "a@example.org" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
        var error = (await missing.JsonAsync()).GetProperty("error");
        Assert.Equal("invalid_request", error.GetProperty("code").GetString());
        Assert.Equal("Check these fields: display_name, password.", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Login_and_logout()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();
        Assert.Equal(HttpStatusCode.NoContent, await browser.PostAsync("/api/v1/auth/logout", null, TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());

        Assert.Equal(
            (HttpStatusCode.Unauthorized, "invalid_credentials"),
            await browser.LoginAsync("first@example.org", "wrong password").RefusalAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("nobody@example.org", TestApp.Password).StatusAsync());

        Assert.Equal(HttpStatusCode.OK, await browser.LoginAsync(" First@Example.org ", TestApp.Password).StatusAsync());
        Assert.Equal(HttpStatusCode.OK, await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task Signing_out_everywhere_else_keeps_this_session_and_the_other_accounts()
    {
        await using var app = await TestApp.StartAsync();
        TestDatabase.OpenRegistration();
        using var here = app.Browser();
        using var phone = app.Browser();
        using var laptop = app.Browser();
        using var someoneElse = app.Browser();
        await here.RegisterAsync();
        await phone.LoginAsync("first@example.org", TestApp.Password);
        await laptop.LoginAsync("first@example.org", TestApp.Password);
        await someoneElse.RegisterAsync("second@example.org", "Second");

        var closed = await here.DeleteAsync("/api/v1/me/other-sessions", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal(2, (await closed.JsonAsync()).GetProperty("closed").GetInt32());
        Assert.Equal(HttpStatusCode.OK, await here.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await phone.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await laptop.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.OK, await someoneElse.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());

        // Asked again, nothing is left to close.
        Assert.Equal(0, (await here.DeleteAsync("/api/v1/me/other-sessions", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("closed").GetInt32());
    }

    [Fact]
    public async Task Signing_out_everywhere_else_counts_the_open_sessions_only()
    {
        var clock = new TestClock();
        await using var app = await TestApp.StartAsync(
            new() { ["RESPAWN_SESSION_DAYS"] = "2" },
            services => services.AddSingleton<TimeProvider>(clock));
        using var old = app.Browser();
        using var here = app.Browser();
        using var phone = app.Browser();
        await old.RegisterAsync();
        clock.Now += TimeSpan.FromDays(1);
        await here.LoginAsync("first@example.org", TestApp.Password);

        // The first session has expired, and the upkeep has not deleted it yet: it signs nobody in.
        clock.Now += TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1);
        await phone.LoginAsync("first@example.org", TestApp.Password);

        var closed = await here.DeleteAsync("/api/v1/me/other-sessions", TestContext.Current.CancellationToken);

        Assert.Equal(1, (await closed.JsonAsync()).GetProperty("closed").GetInt32());
        Assert.Equal(HttpStatusCode.OK, await here.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await phone.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task Signing_out_everywhere_else_asks_for_a_session()
    {
        await using var app = await TestApp.StartAsync();
        using var stranger = app.Browser();

        Assert.Equal(
            (HttpStatusCode.Unauthorized, "not_signed_in"),
            await stranger.DeleteAsync("/api/v1/me/other-sessions", TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task A_new_password_replaces_the_old_one_and_closes_the_other_sessions()
    {
        await using var app = await TestApp.StartAsync();
        using var here = app.Browser();
        using var phone = app.Browser();
        await here.RegisterAsync();
        await phone.LoginAsync("first@example.org", TestApp.Password);
        var before = await OnlyUserAsync(app);

        Assert.Equal(HttpStatusCode.NoContent, await ChangePasswordAsync(here, TestApp.Password, NewPassword).StatusAsync());

        Assert.Equal(HttpStatusCode.OK, await here.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await phone.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        using var later = app.Browser();
        Assert.Equal(
            (HttpStatusCode.Unauthorized, "invalid_credentials"),
            await later.LoginAsync("first@example.org", TestApp.Password).RefusalAsync());
        Assert.Equal(HttpStatusCode.OK, await later.LoginAsync("first@example.org", NewPassword).StatusAsync());

        var after = await OnlyUserAsync(app);
        Assert.NotEqual(before.PasswordHash, after.PasswordHash);
        Assert.NotEqual(before.SecurityStamp, after.SecurityStamp);
    }

    [Fact]
    public async Task A_wrong_current_password_changes_nothing_and_counts_toward_the_lock()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();
        var before = await OnlyUserAsync(app);

        for (var attempt = 1; attempt < 3; attempt++) // the lockout threshold of the test settings
        {
            Assert.Equal(
                (HttpStatusCode.Unauthorized, "invalid_credentials"),
                await ChangePasswordAsync(browser, "wrong password", NewPassword).RefusalAsync());
            Assert.Equal(attempt, (await OnlyUserAsync(app)).AccessFailedCount);
        }

        // The third locks the account: the right password is then refused as a wrong one, here and at a sign-in.
        Assert.Equal(
            (HttpStatusCode.Unauthorized, "invalid_credentials"),
            await ChangePasswordAsync(browser, "wrong password", NewPassword).RefusalAsync());
        Assert.NotNull((await OnlyUserAsync(app)).LockoutEnd);
        Assert.Equal(
            (HttpStatusCode.Unauthorized, "invalid_credentials"),
            await ChangePasswordAsync(browser, TestApp.Password, NewPassword).RefusalAsync());

        // The lock refuses both passwords at a sign-in whatever is kept: only the row says nothing was written.
        var after = await OnlyUserAsync(app);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(before.SecurityStamp, after.SecurityStamp);
        using var other = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, await other.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await other.LoginAsync("first@example.org", NewPassword).StatusAsync());

        // The session that asked stays: the lock stops a password, never a session already open.
        Assert.Equal(HttpStatusCode.OK, await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task An_account_from_a_provider_has_no_password_to_change()
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var browser = app.Browser();
        await browser.SignInAsync(issuer);

        var me = await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).JsonAsync();
        Assert.False(me.GetProperty("has_password").GetBoolean());
        Assert.Equal(
            (HttpStatusCode.Conflict, "no_password"),
            await ChangePasswordAsync(browser, TestApp.Password, NewPassword).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.Conflict, "no_password"),
            await ChangePasswordAsync(browser, TestApp.Password, "short").RefusalAsync());
        Assert.Null((await OnlyUserAsync(app)).PasswordHash);
    }

    [Fact]
    public async Task A_new_password_refused_for_its_length_is_neither_hashed_nor_the_current_one_verified()
    {
        var verified = new List<(string Hash, string Password)>();
        var hashed = new List<string>();
        await using var app = await TestApp.StartAsync(services: services =>
            services.AddScoped<IPasswordHasher<AppUser>>(_ => new RecordingHasher(verified, hashed)));
        using var browser = app.Browser();
        await browser.RegisterAsync();
        hashed.Clear();
        var tooLong = new string('a', AccountOptions.PasswordMaxLength + 1);

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid_request"), await ChangePasswordAsync(browser, TestApp.Password, tooLong).RefusalAsync());
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid_request"), await ChangePasswordAsync(browser, TestApp.Password, "").RefusalAsync());
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid_request"), await ChangePasswordAsync(browser, tooLong, NewPassword).RefusalAsync());
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "weak_password"), await ChangePasswordAsync(browser, TestApp.Password, "short").RefusalAsync());

        Assert.Empty(hashed);
        Assert.Empty(verified);
        Assert.Equal(HttpStatusCode.OK, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
    }

    [Fact]
    public async Task Changing_the_password_asks_for_a_session()
    {
        await using var app = await TestApp.StartAsync();
        using var stranger = app.Browser();

        Assert.Equal(
            (HttpStatusCode.Unauthorized, "not_signed_in"),
            await ChangePasswordAsync(stranger, TestApp.Password, NewPassword).RefusalAsync());
    }

    [Theory]
    [InlineData("/api/v1/auth/register")]
    [InlineData(Login)]
    public async Task A_password_longer_than_a_request_may_carry_is_refused_before_any_hash(string route)
    {
        var verified = new List<(string Hash, string Password)>();
        var hashed = new List<string>();
        await using var app = await TestApp.StartAsync(services: services =>
            services.AddScoped<IPasswordHasher<AppUser>>(_ => new RecordingHasher(verified, hashed)));
        using var browser = app.Browser();
        var password = new string('a', AccountOptions.PasswordMaxLength + 1);
        object body = route == Login
            ? new { email = "first@example.org", password }
            : new { email = "first@example.org", display_name = "First", password };

        Assert.Equal(
            (HttpStatusCode.UnprocessableEntity, "invalid_request"),
            await browser.PostAsJsonAsync(route, body, TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Empty(hashed);
        Assert.Empty(verified);
    }

    [Fact]
    public async Task A_session_ends_at_its_age()
    {
        var clock = new TestClock();
        await using var app = await TestApp.StartAsync(
            new() { ["RESPAWN_SESSION_DAYS"] = "2" },
            services => services.AddSingleton<TimeProvider>(clock));
        using var browser = app.Browser();
        await browser.RegisterAsync();

        clock.Now += TimeSpan.FromDays(2) - TimeSpan.FromMinutes(1);
        Assert.Equal(HttpStatusCode.OK, await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());

        // Using it did not make it last longer.
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task An_e_mail_already_used_is_refused()
    {
        await using var app = await TestApp.StartAsync();
        using var first = app.Browser();
        await first.RegisterAsync();
        TestDatabase.OpenRegistration();

        using var second = app.Browser();
        Assert.Equal(
            (HttpStatusCode.Conflict, "account_exists"),
            await second.RegisterAsync(" First@Example.org ", "Second").RefusalAsync());
    }

    [Fact]
    public async Task Local_sign_in_turned_off_refuses_a_local_sign_in_and_keeps_what_was_opened_before()
    {
        string session;
        await using (var before = await TestApp.StartAsync())
        {
            using var browser = before.Browser();
            session = (await browser.RegisterAsync()).Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        }

        await using var app = TestApp.Create(new()
        {
            ["RESPAWN_LOCAL_SIGN_IN"] = "false",
            ["RESPAWN_OIDC_PROVIDERS"] = FakeIssuer.Providers(FakeIssuer.Issuer),
        });
        using var other = app.Browser();
        await app.ReadyAsync(other);
        TestDatabase.OpenRegistration();

        Assert.False((await other.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("local_sign_in").GetBoolean());
        Assert.Equal(
            (HttpStatusCode.Forbidden, "local_sign_in_disabled"),
            await other.LoginAsync("first@example.org", TestApp.Password).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.Forbidden, "registration_closed"),
            await other.RegisterAsync("second@example.org", "Second").RefusalAsync());

        using var kept = app.Browser();
        kept.DefaultRequestHeaders.Add("Cookie", session);
        Assert.Equal(HttpStatusCode.OK, await kept.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.NoContent, await ChangePasswordAsync(kept, TestApp.Password, NewPassword).StatusAsync());
    }

    [Fact]
    public async Task Local_sign_in_once_turned_off_in_the_database_is_said_at_the_start_until_the_setting_turns_it_off()
    {
        const string Warning = "local sign-in is on, yet accounts.settings still turns it off";
        await using (await TestApp.StartAsync())
        {
            TestDatabase.Run("INSERT INTO accounts.settings (key, value) VALUES ('local_sign_in_enabled', 'false')");
        }

        await using (var on = TestApp.Create())
        {
            using var browser = on.Browser();
            await on.ReadyAsync(browser);
            Assert.True((await browser.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("local_sign_in").GetBoolean());
            Assert.Equal(1, on.Logs.Count(Warning));
        }

        await using var off = TestApp.Create(new()
        {
            ["RESPAWN_LOCAL_SIGN_IN"] = "false",
            ["RESPAWN_OIDC_PROVIDERS"] = FakeIssuer.Providers(FakeIssuer.Issuer),
        });
        using var other = off.Browser();
        await off.ReadyAsync(other);
        Assert.Equal(0, off.Logs.Count(Warning));
    }

    [Theory]
    [InlineData("text/plain", "{}", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("application/json", "{ not json", HttpStatusCode.UnprocessableEntity)]
    public async Task A_body_that_is_not_the_one_expected_is_refused_in_the_format_of_the_api(
        string type, string body, HttpStatusCode status)
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        using var content = new StringContent(body, System.Text.Encoding.UTF8, type);

        var answer = await browser.PostAsync("/api/v1/auth/login", content, TestContext.Current.CancellationToken);

        Assert.Equal(status, answer.StatusCode);
        var error = (await answer.JsonAsync()).GetProperty("error");
        Assert.False(string.IsNullOrEmpty(error.GetProperty("code").GetString()));
        Assert.False(string.IsNullOrEmpty(error.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Repeated_failures_lock_the_account()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();

        using var browser = app.Browser();
        for (var attempt = 0; attempt < 3; attempt++) // the lockout threshold of the test settings
        {
            await browser.LoginAsync("first@example.org", "wrong password");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
    }

    [Fact]
    public async Task A_lock_ends_after_its_time_and_a_sign_in_starts_the_count_again()
    {
        var clock = new TestClock();
        await using var app = await TestApp.StartAsync(
            new() { ["RESPAWN_LOCKOUT_MINUTES"] = "15" },
            services => services.AddSingleton<TimeProvider>(clock));
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();

        // Two failures, under the threshold of three, then the right password: the count starts over,
        // so two more do not lock.
        for (var round = 0; round < 2; round++)
        {
            await browser.LoginAsync("first@example.org", "wrong password");
            await browser.LoginAsync("first@example.org", "wrong password");
            Assert.Equal(HttpStatusCode.OK, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        }

        // Three in a row lock, for a quarter of an hour and no longer.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await browser.LoginAsync("first@example.org", "wrong password");
        }

        clock.Now += TimeSpan.FromMinutes(14);
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(HttpStatusCode.OK, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
    }

    [Fact]
    public async Task A_locked_account_is_verified_like_any_other()
    {
        // The password is checked even when the account is locked: the answer must not come faster.
        var verified = new List<(string Hash, string Password)>();
        await using var app = await TestApp.StartAsync(services: services =>
            services.AddScoped<IPasswordHasher<AppUser>>(_ => new RecordingHasher(verified)));
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await browser.LoginAsync("first@example.org", "wrong password");
        }

        verified.Clear();
        Assert.Equal(
            (HttpStatusCode.Unauthorized, "invalid_credentials"),
            await browser.LoginAsync("first@example.org", TestApp.Password).RefusalAsync());
        Assert.Equal([TestApp.Password], verified.Select(one => one.Password));
    }

    [Fact]
    public async Task No_refusal_waits_for_its_commit_to_reach_the_disk_nor_sends_more_than_another()
    {
        // A wrong password writes the failed-attempt count, and the row lock of any account that exists
        // is written too, where an e-mail nobody has writes nothing: a commit that waited for the disk
        // would take longer for the first ones, and tell who has an account. So every sign-in, whatever
        // its answer, says first that its commit waits for no flush, and every refusal sends the same
        // statements: the count of a wrong password as one UPDATE, with no savepoint and no validation,
        // and in its place an UPDATE of nobody. A sign-in that succeeds waits for the disk again. Read
        // from the commands and transactions EF logs.
        await using var app = await TestApp.StartAsync(new()
        {
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command"] = "Information",
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Transaction"] = "Debug",
        });
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();

        static int Count(string text, string fragment)
        {
            var count = 0;
            for (var at = text.IndexOf(fragment, StringComparison.Ordinal); at >= 0; at = text.IndexOf(fragment, at + 1, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }

        int? readsOfARefusal = null;
        async Task SignInAsync(string email, string password, HttpStatusCode expected)
        {
            var before = app.Logs.Text.Length;
            Assert.Equal(expected, await browser.LoginAsync(email, password).StatusAsync());
            var logged = app.Logs.Text[before..];
            Assert.Equal(1, Count(logged, "SET LOCAL synchronous_commit = off"));
            Assert.Equal(1, Count(logged, "FOR NO KEY UPDATE"));
            Assert.True(
                logged.IndexOf("SET LOCAL synchronous_commit = off", StringComparison.Ordinal)
                    < logged.IndexOf("FOR NO KEY UPDATE", StringComparison.Ordinal),
                $"{email}: the commit's wait is not lifted before the row is locked");

            var awaited = logged.IndexOf("SET LOCAL synchronous_commit = on", StringComparison.Ordinal);
            if (expected == HttpStatusCode.OK)
            {
                Assert.True(
                    awaited > logged.IndexOf("FOR NO KEY UPDATE", StringComparison.Ordinal),
                    $"{email}: a sign-in that succeeds does not wait for its commit to reach the disk");
                return;
            }

            Assert.True(awaited < 0, $"{email}: a refusal waits for its commit to reach the disk");
            Assert.Equal(1, Count(logged, "UPDATE accounts.users"));
            Assert.DoesNotContain("savepoint", logged, StringComparison.OrdinalIgnoreCase);
            var reads = Count(logged, "FROM accounts.users");
            readsOfARefusal ??= reads;
            Assert.True(readsOfARefusal == reads, $"{email}: {reads} reads of the accounts, where another refusal made {readsOfARefusal}");
        }

        await SignInAsync("first@example.org", TestApp.Password, HttpStatusCode.OK);
        await SignInAsync("nobody@example.org", "wrong password", HttpStatusCode.Unauthorized);
        for (var attempt = 0; attempt < 3; attempt++) // the lockout threshold of the test settings
        {
            await SignInAsync("first@example.org", "wrong password", HttpStatusCode.Unauthorized);
        }

        await SignInAsync("first@example.org", TestApp.Password, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_unknown_e_mail_and_an_account_without_a_password_are_verified_too()
    {
        // Against a hash of a password nobody knows: the refusal costs what a wrong password costs.
        var verified = new List<(string Hash, string Password)>();
        await using var app = await TestApp.StartAsync(services: services =>
            services.AddScoped<IPasswordHasher<AppUser>>(_ => new RecordingHasher(verified)));
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();

        verified.Clear();
        Assert.Equal(
            (HttpStatusCode.Unauthorized, "invalid_credentials"),
            await browser.LoginAsync("nobody@example.org", "a password of nobody").RefusalAsync());
        Assert.Equal([(Argon2PasswordHasher.DummyHash, "a password of nobody")], verified);

        // An account that signs in through a provider only.
        TestDatabase.Run("UPDATE accounts.users SET password_hash = NULL");
        verified.Clear();
        Assert.Equal(
            (HttpStatusCode.Unauthorized, "invalid_credentials"),
            await browser.LoginAsync("first@example.org", TestApp.Password).RefusalAsync());
        Assert.Equal([(Argon2PasswordHasher.DummyHash, TestApp.Password)], verified);
    }

    [Fact]
    public async Task Wrong_passwords_sent_together_are_each_counted()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();

        // As many as the lockout threshold of the test settings, at once: none is judged against a count
        // another is about to change, so the account is locked when they are done.
        var attempts = await Task.WhenAll(
            Enumerable.Range(0, 3).Select(_ => browser.LoginAsync("first@example.org", "wrong password")));

        Assert.All(attempts, attempt => Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode));
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
    }

    [Fact]
    public async Task Sign_ins_waiting_for_their_turn_leave_the_database_to_the_others()
    {
        // Two connections for the whole app, and more sign-ins than that sent while every turn to hash
        // is taken: they wait for a turn before their transaction, holding no connection.
        const int Connections = 2;
        using var asked = new SemaphoreSlim(0);
        var turns = new PasswordTurns();
        await using var app = await TestApp.StartAsync(
            new() { ["RESPAWN_DATABASE_URL"] = TestDatabase.UrlWithPoolOf(Connections) },
            services => services.AddSingleton<IPasswordTurns>(new AnnouncedTurns(asked, turns)));
        using var browser = app.Browser();

        using var taken = new SemaphoreSlim(0);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holders = Enumerable.Range(0, PasswordTurns.AtOnce)
            .Select(_ => turns.RunAsync(
                async () =>
                {
                    taken.Release();
                    await release.Task;
                    return true;
                },
                CancellationToken.None))
            .ToArray();
        Task<HttpResponseMessage>[] signIns;
        try
        {
            for (var turn = 0; turn < PasswordTurns.AtOnce; turn++)
            {
                Assert.True(await taken.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
            }

            signIns = [.. Enumerable.Range(0, Connections + 2).Select(n => browser.LoginAsync($"nobody{n}@example.org", TestApp.Password))];
            foreach (var _ in signIns)
            {
                Assert.True(await asked.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
            }

            // A request that reads the database is answered meanwhile.
            Assert.Equal(HttpStatusCode.OK, await browser.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).StatusAsync());
        }
        finally
        {
            release.SetResult();
            await Task.WhenAll(holders);
        }

        // Their turn come, each is judged as usual.
        Assert.All(await Task.WhenAll(signIns), signIn => Assert.Equal(HttpStatusCode.Unauthorized, signIn.StatusCode));
    }

    [Fact]
    public async Task Sign_ins_to_one_account_hold_no_connection_while_their_password_is_verified()
    {
        // Two connections for the whole app, and as many sign-ins to one account as there are turns,
        // stopped while they verify: neither holds a connection, nor waits for the other's transaction
        // with its turn taken.
        const int Connections = 2;
        using var hasher = new HeldHasher();
        await using var app = await TestApp.StartAsync(
            new() { ["RESPAWN_DATABASE_URL"] = TestDatabase.UrlWithPoolOf(Connections) },
            services => services.AddSingleton<IPasswordHasher<AppUser>>(hasher));
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();

        hasher.Hold();
        Task<HttpResponseMessage>[] signIns;
        try
        {
            signIns = [.. Enumerable.Range(0, PasswordTurns.AtOnce).Select(_ => browser.LoginAsync("first@example.org", "wrong password"))];
            foreach (var _ in signIns)
            {
                Assert.True(await hasher.Verifying.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
            }

            // A request that reads the database, and the account itself, is answered meanwhile.
            Assert.Equal(HttpStatusCode.OK, await owner.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        }
        finally
        {
            hasher.LetGo();
        }

        // Verified, each is counted under the account's lock, one after the other.
        Assert.All(await Task.WhenAll(signIns), signIn => Assert.Equal(HttpStatusCode.Unauthorized, signIn.StatusCode));
        Assert.Equal(PasswordTurns.AtOnce, (await OnlyUserAsync(app)).AccessFailedCount);
    }

    [Fact]
    public async Task A_password_changed_while_it_was_verified_signs_nobody_in()
    {
        using var hasher = new HeldHasher();
        await using var app = await TestApp.StartAsync(services: services =>
            services.AddSingleton<IPasswordHasher<AppUser>>(hasher));
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();

        // The right password, verified against the hash the account kept; the account keeps another
        // one by the time the sign-in reaches its transaction.
        hasher.Hold();
        Task<HttpResponseMessage> signIn;
        try
        {
            signIn = browser.LoginAsync("first@example.org", TestApp.Password);
            Assert.True(await hasher.Verifying.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
            var other = new Argon2PasswordHasher().HashPassword(new AppUser(), "another password, set meanwhile");
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Users
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.PasswordHash, other), cancellationToken: TestContext.Current.CancellationToken);
        }
        finally
        {
            hasher.LetGo();
        }

        // What was verified is let go of, and the password verified again, against what the account
        // keeps now: a wrong password, counted once.
        Assert.Equal((HttpStatusCode.Unauthorized, "invalid_credentials"), await signIn.RefusalAsync());
        Assert.Equal(1, (await OnlyUserAsync(app)).AccessFailedCount);
        Assert.Equal(2, hasher.Verified);
        Assert.Equal(HttpStatusCode.OK, await browser.LoginAsync("first@example.org", "another password, set meanwhile").StatusAsync());

        // A password taken away meanwhile signs nobody in either.
        hasher.Hold();
        try
        {
            signIn = browser.LoginAsync("first@example.org", "another password, set meanwhile");
            Assert.True(await hasher.Verifying.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
            TestDatabase.Run("UPDATE accounts.users SET password_hash = NULL");
        }
        finally
        {
            hasher.LetGo();
        }

        Assert.Equal((HttpStatusCode.Unauthorized, "invalid_credentials"), await signIn.RefusalAsync());
    }

    [Fact]
    public async Task A_hash_of_an_older_kind_is_replaced_at_the_first_sign_in()
    {
        using var hasher = new HeldHasher();
        await using var app = await TestApp.StartAsync(services: services =>
            services.AddSingleton<IPasswordHasher<AppUser>>(hasher));
        using var browser = app.Browser();
        await browser.RegisterAsync();
        // The password kept as Argon2id with less memory and fewer passes than today's.
        var old = PasswordHash.ArgonHashString(TestApp.Password, 3, 8 * 1024 * 1024).TrimEnd('\0');
        TestDatabase.Run($"UPDATE accounts.users SET password_hash = '{old}'");
        var hashes = hasher.Hashed;

        // A wrong password leaves it there and hashes nothing: a refusal never pays for the new hash.
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("first@example.org", "wrong password").StatusAsync());
        Assert.Equal((old, hashes), ((await OnlyUserAsync(app)).PasswordHash, hasher.Hashed));

        // Nor does the right one while the account is locked: refused, at the cost of a wrong one. So a
        // right password refused because attempts sent with it locked the account meanwhile is not told
        // from the wrong ones by a slower refusal.
        TestDatabase.Run("UPDATE accounts.users SET lockout_end = now() + interval '1 hour'");
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("first@example.org", "wrong password").StatusAsync());
        Assert.Equal((old, hashes), ((await OnlyUserAsync(app)).PasswordHash, hasher.Hashed));
        TestDatabase.Run("UPDATE accounts.users SET lockout_end = NULL, access_failed_count = 0");

        // Two sign-ins that prove the password, sent together: both verified against the old hash and
        // both let in. The first let in replaces it once its transaction is committed; the other either
        // came in before, and finds it replaced when it would replace it, or after, and is verified
        // again against the new one: one hash or two, and one replacement. Together needs a turn for each.
        Assert.True(PasswordTurns.AtOnce >= 2);
        using var second = app.Browser();
        hasher.Hold();
        Task<HttpResponseMessage>[] signIns;
        try
        {
            signIns = [browser.LoginAsync("first@example.org", TestApp.Password), second.LoginAsync("first@example.org", TestApp.Password)];
            foreach (var _ in signIns)
            {
                Assert.True(await hasher.Verifying.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
            }
        }
        finally
        {
            hasher.LetGo();
        }

        Assert.All(await Task.WhenAll(signIns), signIn => Assert.Equal(HttpStatusCode.OK, signIn.StatusCode));
        var replaced = await OnlyUserAsync(app);
        Assert.NotEqual(old, replaced.PasswordHash);
        Assert.False(PasswordHash.ArgonPasswordNeedsRehash(replaced.PasswordHash!, PasswordHash.StrengthArgon.Interactive));
        Assert.Equal(0, replaced.AccessFailedCount);
        Assert.InRange(hasher.Hashed - hashes, 1, 2);

        // And the new one is the password's, of today's kind: it is kept, and nothing is hashed again.
        var before = hasher.Hashed;
        Assert.Equal(HttpStatusCode.OK, await browser.LoginAsync("first@example.org", TestApp.Password).StatusAsync());
        Assert.Equal((replaced.PasswordHash, before), ((await OnlyUserAsync(app)).PasswordHash, hasher.Hashed));
    }

    [Fact]
    public async Task A_registration_refused_for_what_needs_no_password_hashes_none()
    {
        var hashed = new List<string>();
        await using var app = await TestApp.StartAsync(services: services =>
            services.AddScoped<IPasswordHasher<AppUser>>(_ => new RecordingHasher([], hashed)));
        using var owner = app.Browser();
        await owner.RegisterAsync();
        using var browser = app.Browser();
        hashed.Clear();

        // Closed, then an e-mail that is already an account's: refused before any turn to hash is asked for.
        Assert.Equal(
            (HttpStatusCode.Forbidden, "registration_closed"),
            await browser.RegisterAsync("second@example.org").RefusalAsync());
        TestDatabase.OpenRegistration();
        Assert.Equal(
            (HttpStatusCode.Conflict, "account_exists"),
            await browser.RegisterAsync("first@example.org").RefusalAsync());
        Assert.Empty(hashed);

        Assert.Equal(HttpStatusCode.Created, await browser.RegisterAsync("second@example.org").StatusAsync());
        Assert.Equal([TestApp.Password], hashed);
    }

    [Fact]
    public async Task A_session_ends_with_its_cookie()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        var registered = await browser.RegisterAsync();
        var cookie = registered.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        Assert.StartsWith("respawn_session=", cookie, StringComparison.Ordinal);
        await browser.PostAsync("/api/v1/auth/logout", null, TestContext.Current.CancellationToken);

        // The cookie as it was before signing out, sent again by someone who kept it.
        using var replay = app.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        request.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, await replay.SendAsync(request, TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task An_administrator_opens_registration_and_closes_it_again()
    {
        const string Registration = "/api/v1/instance/registration";
        await using var app = await TestApp.StartAsync();
        using var admin = app.Browser();
        await admin.RegisterAsync();
        using var second = app.Browser();

        // Nobody signed in, then a word that says neither.
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await second.PutAsJsonAsync(Registration, new { open = true }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid_request"), await admin.PutAsJsonAsync(Registration, new { }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());

        Assert.Equal(HttpStatusCode.NoContent, await admin.PutAsJsonAsync(Registration, new { open = true }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
        Assert.True((await second.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("registration_open").GetBoolean());
        Assert.Equal(HttpStatusCode.Created, await second.RegisterAsync("second@example.org", "Second").StatusAsync());

        // The second account is no administrator: it changes nothing.
        Assert.Equal((HttpStatusCode.Forbidden, "forbidden"), await second.PutAsJsonAsync(Registration, new { open = false }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.True((await second.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("registration_open").GetBoolean());

        // Said twice, it is said once; closed, the next one is refused as before.
        Assert.Equal(HttpStatusCode.NoContent, await admin.PutAsJsonAsync(Registration, new { open = true }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.NoContent, await admin.PutAsJsonAsync(Registration, new { open = false }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
        using var third = app.Browser();
        Assert.Equal(
            (HttpStatusCode.Forbidden, "registration_closed"),
            await third.RegisterAsync("third@example.org", "Third").RefusalAsync());
    }

    [Fact]
    public async Task Over_https_the_session_cookie_is_this_hosts_alone()
    {
        await using var app = await TestApp.StartAsync(new() { ["RESPAWN_COOKIE_SECURE"] = "true" });
        using var browser = app.Browser();
        var set = (await browser.RegisterAsync()).Headers.GetValues("Set-Cookie").Single();

        // The prefix a browser enforces: taken from this host only, with Secure, for every path, no Domain.
        Assert.StartsWith("__Host-respawn_session=", set, StringComparison.Ordinal);
        Assert.Contains("; secure", set, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; path=/", set, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", set, StringComparison.OrdinalIgnoreCase);

        // The session is read under that name, and not under the plain one another host could set.
        var token = set.Split(';')[0].Split('=', 2)[1];
        async Task<HttpStatusCode> Me(string cookie)
        {
            using var other = app.Browser();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            request.Headers.Add("Cookie", cookie);
            return await other.SendAsync(request).StatusAsync();
        }

        Assert.Equal(HttpStatusCode.OK, await Me($"__Host-respawn_session={token}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Me($"respawn_session={token}"));

        // Signing out takes it away as it was set: a browser ignores a prefixed cookie told without Secure.
        using var signOut = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        signOut.Headers.Add("Cookie", $"__Host-respawn_session={token}");
        var cleared = (await browser.SendAsync(signOut, TestContext.Current.CancellationToken)).Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-respawn_session=;", cleared, StringComparison.Ordinal);
        Assert.Contains("; secure", cleared, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Unauthorized, await Me($"__Host-respawn_session={token}"));
    }

    [Fact]
    public async Task The_sessions_of_before_the_prefix_are_closed_by_their_migration_and_no_other()
    {
        await using var app = await TestApp.StartAsync();
        using var before = app.Browser();
        Assert.Equal(HttpStatusCode.Created, await before.RegisterAsync().StatusAsync());
        using var after = app.Browser();
        Assert.Equal(HttpStatusCode.OK, await after.LoginAsync("first@example.org", TestApp.Password).StatusAsync());

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        var ct = TestContext.Current.CancellationToken;
        var old = await db.Sessions.OrderBy(s => s.CreatedAt).Select(s => s.Id).FirstAsync(ct);
        await db.Sessions.Where(s => s.Id == old)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.CreatedAt, new DateTimeOffset(2026, 11, 27, 23, 59, 0, TimeSpan.Zero)), ct);

        await db.Database.ExecuteSqlRawAsync(_20261218132735_SessionsOfBeforeThePrefix.Sql, ct);
        await db.Database.ExecuteSqlRawAsync(_20261218132735_SessionsOfBeforeThePrefix.Sql, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, (await before.GetAsync("/api/v1/me", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await after.GetAsync("/api/v1/me", ct)).StatusCode);
    }

    [Fact]
    public async Task A_sign_in_closes_the_session_the_browser_carried()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        var registered = await browser.RegisterAsync();
        var carried = registered.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        // The same browser signs in again: it gets a new session, and the one it carried is closed.
        var signedIn = await browser.LoginAsync("first@example.org", TestApp.Password);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        Assert.NotEqual(carried, signedIn.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        Assert.Equal(HttpStatusCode.OK, await browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());

        using var replay = app.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        request.Headers.Add("Cookie", carried);
        Assert.Equal(HttpStatusCode.Unauthorized, await replay.SendAsync(request, TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task Passwords_are_hashed_a_few_at_a_time()
    {
        // Each hash takes tens of megabytes: whatever asks, no more than a few run together.
        var running = 0;
        var most = 0;
        var turns = new PasswordTurns();
        using var entered = new SemaphoreSlim(0);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = Enumerable.Range(0, PasswordTurns.AtOnce + 3)
            .Select(_ => turns.RunAsync(
                async () =>
                {
                    var now = Interlocked.Increment(ref running);
                    lock (release)
                    {
                        most = Math.Max(most, now);
                    }

                    entered.Release();
                    await release.Task;
                    Interlocked.Decrement(ref running);
                    return true;
                },
                CancellationToken.None))
            .ToArray();

        for (var turn = 0; turn < PasswordTurns.AtOnce; turn++)
        {
            Assert.True(await entered.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
        }

        Assert.False(await entered.WaitAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None));
        release.SetResult();
        await Task.WhenAll(work);
        Assert.Equal(PasswordTurns.AtOnce, most);

        // And an app has one set of turns, whatever asks for one.
        await using var app = await TestApp.StartAsync();
        using var one = app.Services.CreateScope();
        using var other = app.Services.CreateScope();
        Assert.Same(
            one.ServiceProvider.GetRequiredService<IPasswordTurns>(),
            other.ServiceProvider.GetRequiredService<IPasswordTurns>());
        Assert.IsType<PasswordTurns>(one.ServiceProvider.GetRequiredService<IPasswordTurns>());
    }

    [Fact]
    public async Task A_request_from_another_site_is_refused()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        Assert.Equal(
            (HttpStatusCode.Forbidden, "cross_site_request"),
            await browser.LoginAsync("first@example.org", TestApp.Password, ("Origin", "https://elsewhere.example.org")).RefusalAsync());
    }

    [Fact]
    public async Task The_browser_says_where_a_request_comes_from()
    {
        // Sec-Fetch-Site decides when the browser sends it, whatever the Host header became on the way.
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        Task<HttpStatusCode> Code(params (string, string)[] headers) =>
            browser.LoginAsync("nobody@example.org", TestApp.Password, headers).StatusAsync();
        (string, string)[] rewritten = [("Origin", "https://games.example.org"), ("Host", "app.internal:8080")];

        // 401: went through the guard, refused for its credentials only.
        Assert.Equal(HttpStatusCode.Unauthorized, await Code([.. rewritten, ("Sec-Fetch-Site", "same-origin")]));
        Assert.Equal(HttpStatusCode.Unauthorized, await Code(("Sec-Fetch-Site", "none")));
        foreach (var elsewhere in new[] { "cross-site", "same-site", "anything-else" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await Code([.. rewritten, ("Sec-Fetch-Site", elsewhere)]));
        }

        // An Origin matching the Host does not make up for a browser saying the request is cross-site.
        Assert.Equal(HttpStatusCode.Forbidden, await Code(("Origin", "http://localhost"), ("Sec-Fetch-Site", "cross-site")));
        // No Sec-Fetch-Site (an older browser): the Origin is compared with the Host.
        Assert.Equal(HttpStatusCode.Forbidden, await Code(rewritten));
        Assert.Equal(HttpStatusCode.Unauthorized, await Code(("Origin", "http://localhost")));
        // Neither header: not a browser page (a script, a command-line client).
        Assert.Equal(HttpStatusCode.Unauthorized, await Code());
        // A forwarded host is no proof of anything: it is not read.
        Assert.Equal(HttpStatusCode.Forbidden, await Code([.. rewritten, ("X-Forwarded-Host", "games.example.org")]));
    }

    [Fact]
    public async Task The_sign_in_routes_are_rate_limited()
    {
        await using var app = await TestApp.StartAsync(new() { ["RESPAWN_AUTH_RATE_LIMIT"] = "2/minute" });
        using var browser = app.Browser();
        Assert.Equal(
            [HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests],
            await LoginCodesAsync(browser, [null, null, null]));
        // Asked a moment into the window, so that the time left in it differs from the whole window.
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        using var refused = await browser.LoginAsync("x@example.org", TestApp.Password);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_requests"), await refused.RefusalAsync());
        Assert.InRange(refused.Headers.RetryAfter?.Delta ?? TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(58));
    }

    [Fact]
    public async Task Changing_a_password_is_counted_with_the_sign_in_attempts()
    {
        // Registering is the first of the three; a refused change costs two hashes, which the limit bounds.
        await using var app = await TestApp.StartAsync(new() { ["RESPAWN_AUTH_RATE_LIMIT"] = "3/minute" });
        using var browser = app.Browser();
        await browser.RegisterAsync();
        var change = new { current_password = "not the password", new_password = TestApp.Password };

        var codes = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var answer = await browser.PutAsJsonAsync(OwnPassword, change, TestContext.Current.CancellationToken);
            codes.Add(answer.StatusCode);
        }

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], codes);
    }

    [Fact]
    public async Task A_forged_forwarded_address_does_not_dodge_the_rate_limit()
    {
        // The peer is not a listed proxy (the default): what it says about the client's address is ignored.
        await using var app = await TestApp.StartAsync(new() { ["RESPAWN_AUTH_RATE_LIMIT"] = "2/minute" });
        using var browser = app.Browser();
        Assert.Equal(
            [HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests],
            await LoginCodesAsync(browser, ["203.0.113.1", "203.0.113.2", "203.0.113.3"]));
    }

    [Fact]
    public async Task Clients_behind_a_trusted_proxy_are_limited_one_by_one()
    {
        // With the proxy listed in RESPAWN_TRUSTED_PROXIES, each visitor has its own count.
        await using var app = await TestApp.StartAsync(new()
        {
            ["RESPAWN_AUTH_RATE_LIMIT"] = "2/minute",
            ["RESPAWN_TRUSTED_PROXIES"] = "198.51.100.0/24",
        });
        app.Peer = IPAddress.Parse("198.51.100.1");
        using var browser = app.Browser();
        Assert.Equal(
            [HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized],
            await LoginCodesAsync(browser, ["203.0.113.1", "203.0.113.1", "203.0.113.2"]));
        Assert.Equal(
            [HttpStatusCode.TooManyRequests, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests],
            await LoginCodesAsync(browser, ["203.0.113.1", "203.0.113.2", "203.0.113.2"]));
        // A visitor adding addresses of its own in front of the one the proxy appends stays in its bucket.
        Assert.Equal([HttpStatusCode.TooManyRequests], await LoginCodesAsync(browser, ["198.51.100.7, 203.0.113.1"]));
    }

    [Fact]
    public async Task A_proxy_that_is_not_listed_is_reported_once()
    {
        // Behind a proxy the app was not told about, the shared rate limit must not stay silent.
        const string warning = "RESPAWN_TRUSTED_PROXIES does not list";
        await using var app = await TestApp.StartAsync(new() { ["RESPAWN_TRUSTED_PROXIES"] = "198.51.100.1" });
        using var browser = app.Browser();

        // A listed proxy, then no proxy at all: nothing to report.
        app.Peer = IPAddress.Parse("198.51.100.1");
        await LoginCodesAsync(browser, ["203.0.113.1"]);
        app.Peer = IPAddress.Parse("203.0.113.200");
        await LoginCodesAsync(browser, [null]);
        Assert.Equal(0, app.Logs.Count(warning));

        app.Peer = IPAddress.Parse("198.51.100.9");
        await LoginCodesAsync(browser, ["203.0.113.1", "203.0.113.2", "198.51.100.7, 203.0.113.3"]);
        Assert.Equal(1, app.Logs.Count(warning));
    }

    [Fact]
    public async Task An_unknown_route_answers_in_the_error_format()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        Assert.Equal((HttpStatusCode.NotFound, "http_error"), await browser.GetAsync("/api/v1/nothing-here", TestContext.Current.CancellationToken).RefusalAsync());
    }

    private static async Task<HttpStatusCode[]> LoginCodesAsync(HttpClient browser, string?[] forwardedFor)
    {
        var codes = new List<HttpStatusCode>();
        foreach (var address in forwardedFor)
        {
            (string, string)[] headers = address is null ? [] : [("X-Forwarded-For", address)];
            codes.Add(await browser.LoginAsync("x@example.org", TestApp.Password, headers).StatusAsync());
        }

        return [.. codes];
    }

    private static Task<HttpResponseMessage> ChangePasswordAsync(HttpClient browser, string current, string replacement) =>
        browser.PutAsJsonAsync(OwnPassword, new { current_password = current, new_password = replacement }, TestContext.Current.CancellationToken);

    /// <summary>The turns to hash of one app, saying when one is asked for.</summary>
    private sealed class AnnouncedTurns(SemaphoreSlim asked, PasswordTurns turns) : IPasswordTurns
    {
        public Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
        {
            asked.Release();
            return turns.RunAsync(work, ct);
        }
    }

    /// <summary>The one account of the instance, as the database keeps it now.</summary>
    private static async Task<AppUser> OnlyUserAsync(TestApp app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Users.AsNoTracking().SingleAsync();
    }

    /// <summary>The real hasher, which a test stops while it verifies: each verification says it began,
    /// then waits to be let go. It counts the passwords it hashes.</summary>
    private sealed class HeldHasher : IPasswordHasher<AppUser>, IDisposable
    {
        private readonly Argon2PasswordHasher _hasher = new();

        private readonly ManualResetEventSlim _free = new(initialState: true);

        private int _hashed;

        private int _verified;

        public SemaphoreSlim Verifying { get; } = new(0);

        /// <summary>How many passwords were hashed.</summary>
        public int Hashed => _hashed;

        /// <summary>How many passwords were verified.</summary>
        public int Verified => _verified;

        public void Hold() => _free.Reset();

        public void LetGo() => _free.Set();

        public void Dispose()
        {
            _free.Dispose();
            Verifying.Dispose();
        }

        public string HashPassword(AppUser user, string password)
        {
            Interlocked.Increment(ref _hashed);
            return _hasher.HashPassword(user, password);
        }

        public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verified);
            if (!_free.IsSet)
            {
                Verifying.Release();
                Assert.True(_free.Wait(TimeSpan.FromSeconds(60)), "the verification was never let go");
            }

            return _hasher.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    /// <summary>The real hasher, noting each password it is asked to verify, and the hash it is verified
    /// against, and each password it is asked to hash.</summary>
    private sealed class RecordingHasher(List<(string Hash, string Password)> verified, List<string>? hashed = null) : IPasswordHasher<AppUser>
    {
        private readonly Argon2PasswordHasher _hasher = new();

        public string HashPassword(AppUser user, string password)
        {
            hashed?.Add(password);
            return _hasher.HashPassword(user, password);
        }

        public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            verified.Add((hashedPassword, providedPassword));
            return _hasher.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
