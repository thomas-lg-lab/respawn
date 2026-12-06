using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Api;
using Respawn.Games.Infrastructure.Credentials;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Ports;
using Respawn.Games.Tests.Support;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>An owner's own Steam Web API key on their linked account: kept encrypted, never answered,
/// and the only key the sync reads that account with once it is given. Steam answers from memory.</summary>
public sealed class OwnKeyTests
{
    /// <summary>A key in the shape of Steam's, other than the instance's. Nobody's.</summary>
    private const string OwnKey = "FEDCBA9876543210FEDCBA9876543210";

    /// <summary>An encryption key for the tests: 32 bytes in base64. Nobody's.</summary>
    private static readonly string Encryption = Convert.ToBase64String([.. Enumerable.Range(1, 32).Select(i => (byte)i)]);

    /// <summary>Another one, for an instance whose encryption key changed. Nobody's.</summary>
    private static readonly string OtherEncryption = Convert.ToBase64String([.. Enumerable.Range(101, 32).Select(i => (byte)i)]);

    [Fact]
    public async Task A_key_given_on_the_account_reads_it_and_is_never_answered()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        Assert.False(await HasOwnKeyAsync(browser));

        Assert.Equal(HttpStatusCode.NoContent, await browser.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key = $" {OwnKey} " }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());

        var listed = await browser.GetStringAsync("/api/v1/linked-accounts", TestContext.Current.CancellationToken);
        Assert.True(await HasOwnKeyAsync(browser));
        Assert.DoesNotContain(OwnKey, listed, StringComparison.OrdinalIgnoreCase);

        var run = await SyncNowAsync(browser, account);
        Assert.Equal(("succeeded", true), (run.GetProperty("outcome").GetString(), run.GetProperty("own_key").GetBoolean()));
        Assert.Equal([OwnKey], steam.Requests.Select(request => request.Key));

        // Stored sealed: neither the key nor its bytes are in the row, and nothing of it in the log.
        await using var scope = app.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().LinkedAccounts.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(row.Credential);
        Assert.NotNull(row.CredentialSetAt);
        Assert.DoesNotContain(OwnKey, Encoding.Latin1.GetString(row.Credential), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OwnKey, app.Logs.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_key_steam_refuses_fails_visibly_and_the_instance_key_is_never_tried()
    {
        var steam = new FakeSteam { Status = HttpStatusCode.Forbidden };
        await using var app = await StartAsync(steam);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await SetKeyAsync(browser, account);

        var run = await SyncNowAsync(browser, account);

        Assert.Equal(
            ("failed", "refused", true),
            (run.GetProperty("outcome").GetString(), run.GetProperty("error").GetString(), run.GetProperty("own_key").GetBoolean()));
        Assert.Equal([OwnKey], steam.Requests.Select(request => request.Key));
        await using var scope = app.Services.CreateAsyncScope();
        var kept = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().SyncRuns.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Steam refused the key given on this account (403)", kept.Detail);
        Assert.True(kept.OwnCredential);

        // The schedule says the same, and does not fall back either.
        Assert.Equal(1, await TurnAsync(app));
        Assert.Equal([OwnKey, OwnKey], steam.Requests.Select(request => request.Key));
    }

    [Fact]
    public async Task The_instance_key_refused_is_said_to_be_the_instances()
    {
        var steam = new FakeSteam { Status = HttpStatusCode.Unauthorized };
        await using var app = await StartAsync(steam);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        var run = await SyncNowAsync(browser, account);

        Assert.Equal(("refused", false), (run.GetProperty("error").GetString(), run.GetProperty("own_key").GetBoolean()));
        await using var scope = app.Services.CreateAsyncScope();
        var kept = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().SyncRuns.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Steam refused the instance's key (401)", kept.Detail);
    }

    [Fact]
    public async Task A_key_taken_away_leaves_the_instance_key()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        await using var app = await StartAsync(steam, clock: clock);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await SetKeyAsync(browser, account);
        await SyncNowAsync(browser, account);

        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}/key", TestContext.Current.CancellationToken).StatusAsync());
        Assert.False(await HasOwnKeyAsync(browser));
        // Taking away what is not there changes nothing.
        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}/key", TestContext.Current.CancellationToken).StatusAsync());

        clock.Advance(SyncSchedule.ManualPause);
        var run = await SyncNowAsync(browser, account);
        Assert.False(run.GetProperty("own_key").GetBoolean());
        Assert.Equal([OwnKey, FakeSteam.Key], steam.Requests.Select(request => request.Key));

        await using var scope = app.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().LinkedAccounts.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(row.Credential);
        Assert.Null(row.CredentialSetAt);
    }

    [Fact]
    public async Task An_instance_without_a_steam_key_reads_with_the_owners()
    {
        var steam = new FakeSteam();
        var nowhere = Path.Combine(Path.GetTempPath(), $"respawn-no-steam-key-{Guid.NewGuid():N}");
        await using var app = await StartAsync(steam, new() { ["RESPAWN_STEAM_API_KEY"] = null, ["RESPAWN_STEAM_API_KEY_FILE"] = nowhere });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await SetKeyAsync(browser, account);

        var run = await SyncNowAsync(browser, account);

        Assert.Equal("succeeded", run.GetProperty("outcome").GetString());
        Assert.Equal([OwnKey], steam.Requests.Select(request => request.Key));
    }

    [Fact]
    public async Task A_key_the_instance_can_no_longer_open_fails_and_steam_is_not_asked()
    {
        var steam = new FakeSteam();
        var file = Path.Combine(Path.GetTempPath(), $"respawn-encryption-key-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(file, Encryption, TestContext.Current.CancellationToken);
        await using var app = await StartAsync(steam, new() { ["RESPAWN_ENCRYPTION_KEY"] = null, ["RESPAWN_ENCRYPTION_KEY_FILE"] = file });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await SetKeyAsync(browser, account);

        // The instance's encryption key changes: what was sealed with the old one stays shut.
        await File.WriteAllTextAsync(file, OtherEncryption, TestContext.Current.CancellationToken);
        JsonElement run;
        try
        {
            run = await SyncNowAsync(browser, account);
        }
        finally
        {
            File.Delete(file);
        }


        Assert.Equal(
            ("failed", "not_configured", true),
            (run.GetProperty("outcome").GetString(), run.GetProperty("error").GetString(), run.GetProperty("own_key").GetBoolean()));
        Assert.Empty(steam.Requests);
        await using var scope = app.Services.CreateAsyncScope();
        var kept = await scope.ServiceProvider.GetRequiredService<GamesDbContext>().SyncRuns.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("the key given on this account cannot be read: the instance's encryption key is not the one it was kept with", kept.Detail);
    }

    [Fact]
    public async Task A_key_changed_with_the_previous_one_given_reads_on_and_is_sealed_again_with_the_new_one()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        var file = Path.Combine(Path.GetTempPath(), $"respawn-encryption-key-{Guid.NewGuid():N}");
        var previous = file + "-previous";
        await File.WriteAllTextAsync(file, Encryption, TestContext.Current.CancellationToken);
        try
        {
            await using var app = await StartAsync(steam, new()
            {
                ["RESPAWN_ENCRYPTION_KEY"] = null,
                ["RESPAWN_ENCRYPTION_KEY_FILE"] = file,
                ["RESPAWN_ENCRYPTION_KEY_PREVIOUS_FILE"] = previous,
            }, clock);
            using var browser = app.Browser();
            var account = await LinkAsync(app, browser);
            await SetKeyAsync(browser, account);

            // The key changes, the old one given as the previous: the account is read with its own key.
            await File.WriteAllTextAsync(file, OtherEncryption, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(previous, Encryption, TestContext.Current.CancellationToken);
            Assert.Equal(("succeeded", true), Outcome(await SyncNowAsync(browser, account)));

            // Sealed again as it was read: the previous key taken away, it still reads.
            File.Delete(previous);
            clock.Advance(SyncSchedule.ManualPause);
            Assert.Equal(("succeeded", true), Outcome(await SyncNowAsync(browser, account)));
            Assert.Equal([OwnKey, OwnKey], steam.Requests.Select(request => request.Key));
        }
        finally
        {
            File.Delete(file);
            File.Delete(previous);
        }
    }

    [Fact]
    public async Task While_the_key_changes_the_schedule_seals_again_every_key_and_says_when_the_previous_one_can_go()
    {
        var (steam, clock) = (new FakeSteam(), new TestClock());
        var file = Path.Combine(Path.GetTempPath(), $"respawn-encryption-key-{Guid.NewGuid():N}");
        var previous = file + "-previous";
        await File.WriteAllTextAsync(file, Encryption, TestContext.Current.CancellationToken);
        try
        {
            await using var app = await StartAsync(steam, new()
            {
                ["RESPAWN_ENCRYPTION_KEY"] = null,
                ["RESPAWN_ENCRYPTION_KEY_FILE"] = file,
                ["RESPAWN_ENCRYPTION_KEY_PREVIOUS_FILE"] = previous,
            }, clock);
            using var browser = app.Browser();
            var account = await LinkAsync(app, browser);
            await SetKeyAsync(browser, account);

            // No previous key: the schedule reads nothing and says nothing.
            Assert.Equal(1, await TurnAsync<EncryptionKeyScheduler>(app));
            Assert.Equal(0, app.Logs.Count("encryption key:"));

            // A previous key that is not one is said once, while it lasts.
            await File.WriteAllTextAsync(previous, "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", TestContext.Current.CancellationToken);
            await TurnAsync<EncryptionKeyScheduler>(app);
            await TurnAsync<EncryptionKeyScheduler>(app);
            Assert.Equal(1, app.Logs.Count("previous encryption key is not random"));

            // The key changes: the account is sealed again without being synced, and the log says, once,
            // that the previous key can go.
            await File.WriteAllTextAsync(file, OtherEncryption, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(previous, Encryption, TestContext.Current.CancellationToken);
            await TurnAsync<EncryptionKeyScheduler>(app);
            await TurnAsync<EncryptionKeyScheduler>(app);
            Assert.Equal(1, app.Logs.Count("1 sealed again with the current encryption key"));
            Assert.Equal(1, app.Logs.Count("RESPAWN_ENCRYPTION_KEY_PREVIOUS (or its file) can be removed"));
            Assert.Empty(steam.Requests);

            File.Delete(previous);
            Assert.Equal(("succeeded", true), Outcome(await SyncNowAsync(browser, account)));
            Assert.Equal([OwnKey], steam.Requests.Select(request => request.Key));
            Assert.DoesNotContain(OwnKey, app.Logs.Text, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(file);
            File.Delete(previous);
        }
    }

    [Fact]
    public async Task A_key_given_between_its_read_and_its_sealing_again_is_never_overwritten()
    {
        const string NewKey = "0123456789ABCDEF0123456789ABCDEF";
        var steam = new FakeSteam();
        var file = Path.Combine(Path.GetTempPath(), $"respawn-encryption-key-{Guid.NewGuid():N}");
        var previous = file + "-previous";
        await File.WriteAllTextAsync(file, Encryption, TestContext.Current.CancellationToken);
        try
        {
            await using var app = await StartAsync(steam, new()
            {
                ["RESPAWN_ENCRYPTION_KEY"] = null,
                ["RESPAWN_ENCRYPTION_KEY_FILE"] = file,
                ["RESPAWN_ENCRYPTION_KEY_PREVIOUS_FILE"] = previous,
            });
            using var browser = app.Browser();
            var account = await LinkAsync(app, browser);
            await SetKeyAsync(browser, account);
            await File.WriteAllTextAsync(file, OtherEncryption, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(previous, Encryption, TestContext.Current.CancellationToken);

            // A read opens the old key with the previous encryption key...
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GamesDbContext>();
            var kept = (await db.LinkedAccounts.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Credential!;
            var opened = scope.ServiceProvider.GetRequiredService<CredentialCipher>().Open(account, kept);
            var sealedAgain = Assert.IsType<byte[]>(opened.SealedAgain);

            // ...the owner gives another one meanwhile...
            Assert.Equal(HttpStatusCode.NoContent, await browser.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key = NewKey }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());

            // ...and the read's sealing again does not put the old one back.
            var store = Assert.IsType<EfCredentialStore>(scope.ServiceProvider.GetRequiredService<ICredentialStore>());
            Assert.False(await store.KeepSealedAgainAsync(account, kept, sealedAgain, TestContext.Current.CancellationToken));
            Assert.Equal(NewKey, await store.FindAsync(account, TestContext.Current.CancellationToken));
            Assert.Equal(("succeeded", true), Outcome(await SyncNowAsync(browser, account)));
            Assert.Equal([NewKey], steam.Requests.Select(request => request.Key));
        }
        finally
        {
            File.Delete(file);
            File.Delete(previous);
        }
    }

    [Fact]
    public async Task Without_an_encryption_key_nobody_can_give_a_key()
    {
        var steam = new FakeSteam();
        var nowhere = Path.Combine(Path.GetTempPath(), $"respawn-no-encryption-key-{Guid.NewGuid():N}");
        await using var app = await StartAsync(steam, new() { ["RESPAWN_ENCRYPTION_KEY"] = null, ["RESPAWN_ENCRYPTION_KEY_FILE"] = nowhere });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        Assert.Equal(
            (HttpStatusCode.ServiceUnavailable, "keys_unavailable"),
            await browser.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key = OwnKey }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.False(await HasOwnKeyAsync(browser));

        // And the instance's key still reads the account.
        Assert.Equal("succeeded", (await SyncNowAsync(browser, account)).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task An_encryption_key_given_in_a_file_is_used()
    {
        var steam = new FakeSteam();
        var file = Path.Combine(Path.GetTempPath(), $"respawn-encryption-key-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(file, Encryption + "\n", TestContext.Current.CancellationToken);
        try
        {
            await using var app = await StartAsync(steam, new() { ["RESPAWN_ENCRYPTION_KEY"] = null, ["RESPAWN_ENCRYPTION_KEY_FILE"] = file });
            using var browser = app.Browser();
            var account = await LinkAsync(app, browser);
            await SetKeyAsync(browser, account);
            Assert.Equal("succeeded", (await SyncNowAsync(browser, account)).GetProperty("outcome").GetString());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("not a key", HttpStatusCode.BadRequest, "invalid_key")]
    [InlineData("key-with-dashes", HttpStatusCode.BadRequest, "invalid_key")]
    // Nothing but spaces is no key at all: the request itself is refused.
    [InlineData("   ", HttpStatusCode.UnprocessableEntity, "invalid_request")]
    public async Task What_is_not_a_steam_key_is_refused_before_it_is_kept(string key, HttpStatusCode status, string code)
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        var refusal = await browser.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync();

        Assert.Equal((status, code), refusal);
        Assert.False(await HasOwnKeyAsync(browser));
        Assert.Empty(steam.Requests);
    }

    [Fact]
    public async Task The_yearly_reviews_are_read_with_the_owner_s_key_too()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await SetKeyAsync(browser, account);
        Assert.Equal("succeeded", (await SyncNowAsync(browser, account)).GetProperty("outcome").GetString());

        Assert.Equal(1, await TurnAsync<YearReviewScheduler>(app));

        // The owner's key and that one only, as for the library: never the instance's beside it.
        var reviews = steam.Requests.Where(request => request.Address.AbsolutePath.Contains("YearInReview", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(reviews);
        Assert.All(reviews, request => Assert.Equal(OwnKey, request.Key));
    }

    [Fact]
    public async Task Only_the_owner_gives_or_takes_away_a_key()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam);
        using var owner = app.Browser();
        using var other = app.Browser();
        using var nobody = app.Browser();
        var account = await LinkAsync(app, owner);
        await SetKeyAsync(owner, account);
        TestDatabase.OpenRegistration();
        await LinkAsync(app, other, "76561190000000002", "second@example.org");

        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_linked_account"),
            await other.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key = FakeSteam.Key }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal((HttpStatusCode.NotFound, "unknown_linked_account"), await other.DeleteAsync($"/api/v1/linked-accounts/{account}/key", TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(
            (HttpStatusCode.NotFound, "unknown_linked_account"),
            await owner.PutAsJsonAsync($"/api/v1/linked-accounts/{Guid.NewGuid()}/key", new { key = OwnKey }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await nobody.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key = OwnKey }, cancellationToken: TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await nobody.DeleteAsync($"/api/v1/linked-accounts/{account}/key", TestContext.Current.CancellationToken).StatusAsync());

        // The owner's key is still theirs.
        Assert.True(await HasOwnKeyAsync(owner));
        await SyncNowAsync(owner, account);
        Assert.Equal([OwnKey], steam.Requests.Select(request => request.Key));
    }

    [Fact]
    public async Task Giving_and_taking_away_keys_is_rate_limited()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam, new() { ["RESPAWN_AUTH_RATE_LIMIT"] = "2/minute" });
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);

        await SetKeyAsync(browser, account);
        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}/key", TestContext.Current.CancellationToken).StatusAsync());
        Assert.Equal(
            (HttpStatusCode.TooManyRequests, "too_many_requests"),
            await browser.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key = OwnKey }, cancellationToken: TestContext.Current.CancellationToken).RefusalAsync());
        Assert.False(await HasOwnKeyAsync(browser));

        // A bucket of its own: the other routes of the account still answer.
        Assert.Equal("succeeded", (await SyncNowAsync(browser, account)).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task A_key_goes_with_its_account_when_it_is_unlinked()
    {
        var steam = new FakeSteam();
        await using var app = await StartAsync(steam);
        using var browser = app.Browser();
        var account = await LinkAsync(app, browser);
        await SetKeyAsync(browser, account);

        Assert.Equal(HttpStatusCode.NoContent, await browser.DeleteAsync($"/api/v1/linked-accounts/{account}", TestContext.Current.CancellationToken).StatusAsync());

        // Linked again: a new account, read with the instance's key.
        var again = await LinkAsync(app, browser, register: false);
        Assert.False(await HasOwnKeyAsync(browser));
        Assert.False((await SyncNowAsync(browser, again)).GetProperty("own_key").GetBoolean());
        Assert.Equal([FakeSteam.Key], steam.Requests.Select(request => request.Key));
    }

    [Fact]
    public void A_sealed_key_opens_only_for_its_account_and_with_its_encryption_key()
    {
        var encryption = new EncryptionOptions { Key = Encryption, KeyFile = "", PreviousKeyFile = "" };
        var cipher = new CredentialCipher(() => encryption);
        var (one, two) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        var kept = cipher.Seal(one, OwnKey);

        Assert.Equal(new Opened(OwnKey, null), cipher.Open(one, kept));
        // A new nonce each time: the same key sealed twice is never the same bytes.
        Assert.NotEqual(kept, cipher.Seal(one, OwnKey));
        Assert.Throws<CredentialException>(() => cipher.Open(two, kept));
        var other = new CredentialCipher(() => new EncryptionOptions { Key = OtherEncryption, KeyFile = "", PreviousKeyFile = "" });
        Assert.Throws<CredentialException>(() => other.Open(one, kept));
        var tampered = kept.ToArray();
        tampered[^1] ^= 1;
        Assert.Throws<CredentialException>(() => cipher.Open(one, tampered));
        Assert.Throws<CredentialException>(() => cipher.Open(one, [2, .. kept[1..]]));
        Assert.Throws<CredentialException>(() => new CredentialCipher(() => new EncryptionOptions { Key = "c2hvcnQ=", KeyFile = "", PreviousKeyFile = "" }).Seal(one, OwnKey));
    }

    [Fact]
    public void While_the_key_changes_what_the_previous_one_sealed_still_opens_for_its_account_only()
    {
        var (one, two) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var kept = new CredentialCipher(() => new EncryptionOptions { Key = Encryption, KeyFile = "", PreviousKeyFile = "" }).Seal(one, OwnKey);

        var rotating = new CredentialCipher(() => new EncryptionOptions
        {
            Key = OtherEncryption,
            KeyFile = "",
            PreviousKey = Encryption,
            PreviousKeyFile = "",
        });
        var opened = rotating.Open(one, kept);
        Assert.Equal(OwnKey, opened.Credential);
        Assert.Throws<CredentialException>(() => rotating.Open(two, kept));

        // Sealed again as it was opened, with the current key: that key opens it alone.
        var current = new CredentialCipher(() => new EncryptionOptions { Key = OtherEncryption, KeyFile = "", PreviousKeyFile = "" });
        Assert.Equal(new Opened(OwnKey, null), current.Open(one, Assert.IsType<byte[]>(opened.SealedAgain)));
        Assert.Equal(new Opened(OwnKey, null), rotating.Open(one, opened.SealedAgain));

        // A previous key that is not the one it was sealed with opens nothing, and a placeholder is refused.
        var wrong = new CredentialCipher(() => new EncryptionOptions
        {
            Key = OtherEncryption,
            KeyFile = "",
            PreviousKey = OtherEncryption,
            PreviousKeyFile = "",
        });
        Assert.Throws<CredentialException>(() => wrong.Open(one, kept));
        var placeholder = new CredentialCipher(() => new EncryptionOptions
        {
            Key = OtherEncryption,
            KeyFile = "",
            PreviousKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            PreviousKeyFile = "",
        });
        // Said with what it hides: the current key does not open it either.
        Assert.Equal(
            "the instance's encryption key is not the one it was kept with, and what the instance was given as its previous encryption key is not random: make one with openssl rand -base64 32",
            Assert.Throws<CredentialException>(() => placeholder.Open(one, kept)).Message);
        Assert.Throws<CredentialException>(() => placeholder.HasPrevious());

        // With no previous key, nothing is checked: an instance without any encryption key is fine too.
        Assert.False(current.HasPrevious());
        Assert.False(new CredentialCipher(() => new EncryptionOptions { KeyFile = "", PreviousKeyFile = "" }).HasPrevious());
        Assert.True(rotating.HasPrevious());
    }

    [Theory]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // 32 zeros
    [InlineData("QUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUE=")] // "A" 32 times
    [InlineData("Y2hhbmdlbWVjaGFuZ2VtZWNoYW5nZW1lY2hhbmdlbWU=")] // "changeme" 4 times
    public void A_placeholder_is_not_taken_as_an_encryption_key(string placeholder)
    {
        var error = Assert.Throws<CredentialException>(() => new EncryptionOptions { Key = placeholder, KeyFile = "", PreviousKeyFile = "" }.Resolve());
        Assert.Contains("not random", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(placeholder, error.Message, StringComparison.Ordinal);
    }

    private static Task<TestApp> StartAsync(FakeSteam steam, Dictionary<string, string?>? settings = null, TestClock? clock = null)
    {
        var all = new Dictionary<string, string?> { ["RESPAWN_ENCRYPTION_KEY"] = Encryption };
        foreach (var (key, value) in settings ?? [])
        {
            all[key] = value;
        }

        return steam.StartAppAsync(all, services =>
        {
            if (clock is not null)
            {
                services.AddSingleton<TimeProvider>(clock);
            }
        });
    }

    private static async Task<Guid> LinkAsync(
        TestApp app, HttpClient browser, string steamId = SteamId, string email = "first@example.org", bool register = true)
    {
        var owner = register
            ? await OwnerAsync(browser, email)
            : (await browser.GetAsync("/api/v1/me").JsonAsync()).GetProperty("id").GetGuid();
        return (await Fixtures.LinkAsync(app, owner, steamId)).Id;
    }

    private static async Task SetKeyAsync(HttpClient browser, Guid account) =>
        Assert.Equal(HttpStatusCode.NoContent, await browser.PutAsJsonAsync($"/api/v1/linked-accounts/{account}/key", new { key = OwnKey }).StatusAsync());

    private static async Task<bool> HasOwnKeyAsync(HttpClient browser) =>
        (await browser.GetAsync("/api/v1/linked-accounts").JsonAsync()).GetProperty("accounts")[0].GetProperty("has_own_key").GetBoolean();

    private static (string?, bool) Outcome(JsonElement run) =>
        (run.GetProperty("outcome").GetString(), run.GetProperty("own_key").GetBoolean());

    private static async Task<JsonElement> SyncNowAsync(HttpClient browser, Guid account)
    {
        var answer = await browser.PostAsync($"/api/v1/linked-accounts/{account}/sync", null);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return await answer.JsonAsync();
    }

    private static Task<int> TurnAsync(TestApp app) =>
        TurnAsync<SyncScheduler>(app);

}
