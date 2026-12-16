using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Respawn.Accounts;
using Respawn.Accounts.Ports;
using Respawn.Accounts.Infrastructure.Persistence;

namespace Respawn.Accounts.Infrastructure.Identity;

/// <summary>Accounts through ASP.NET Core Identity: its UserManager hashes and verifies passwords,
/// counts failed sign-ins and locks the account (a failure through its lockout store, saved here in one
/// statement, as Identity would count it). This class only decides in which order to ask, and
/// that a password is hashed or verified in its turn and outside any transaction: with Identity's own
/// hasher and validators, asked directly where its UserManager would hash with the transaction open.</summary>
internal sealed class IdentityUserDirectory(
    UserManager<AppUser> users,
    IUserStore<AppUser> store,
    IPasswordHasher<AppUser> hasher,
    IPasswordTurns turns,
    AccountsDbContext db,
    TimeProvider clock,
    ILogger<IdentityUserDirectory> logger) : IUserDirectory
{
    public Task<bool> AnyAsync(CancellationToken ct) => db.Users.AnyAsync(ct);

    public async Task<Account?> FindByEmailAsync(string email, CancellationToken ct) =>
        ToAccount(await users.FindByEmailAsync(email));

    public async Task<Account?> FindByExternalIdentityAsync(string issuer, string subject, CancellationToken ct) =>
        ToAccount(await users.FindByLoginAsync(issuer, subject));

    public async Task<Account> CreateAsync(
        string? email, string displayName, HashedPassword? password, bool isAdmin, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        var user = new AppUser
        {
            Id = id,
            UserName = id.ToString("N"), // Identity wants a unique user name; accounts are known by e-mail
            Email = email,
            DisplayName = displayName,
            IsAdmin = isAdmin,
            CreatedAt = clock.GetUtcNow(),
            PasswordHash = password is null ? null : Own(password).Hash,
        };

        IdentityResult result;
        try
        {
            result = await users.CreateAsync(user);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new AccountException(AccountError.AccountExists);
        }

        if (!result.Succeeded)
        {
            throw new InvalidOperationException("the account was refused: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }

        return ToAccount(user)!;
    }

    public async Task<HashedPassword> HashPasswordAsync(string email, string displayName, string password, CancellationToken ct)
    {
        RequireNoTransaction();

        // What UserManager.CreateAsync(user, password) does before it writes: Identity's validators,
        // then its hasher, both given the account as it is about to be, which does not exist yet.
        var account = new AppUser { Email = email, DisplayName = displayName };
        foreach (var validator in users.PasswordValidators)
        {
            if (!(await validator.ValidateAsync(users, account, password)).Succeeded)
            {
                throw new AccountException(AccountError.WeakPassword);
            }
        }

        return new Hashed(await turns.RunAsync(() => Task.FromResult(hasher.HashPassword(account, password)), ct));
    }

    public async Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken ct)
    {
        RequireNoTransaction();

        // Read and let go of: nothing of the account is held while its password is verified.
        var normalized = users.NormalizeEmail(email);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);

        return await turns.RunAsync(
            () =>
            {
                if (user?.PasswordHash is not { } kept)
                {
                    _ = hasher.VerifyHashedPassword(user!, Argon2PasswordHasher.DummyHash, password);
                    return Task.FromResult<PasswordCheck>(new Verified(accountId: null, hash: null, valid: false, upgrade: false));
                }

                // Only verified here, right or wrong, locked or not: a hash of an older kind is replaced
                // once the sign-in is let in (UpgradePasswordAsync), so a refusal never pays for it. A
                // right password refused because attempts sent with it locked the account meanwhile is
                // refused in the time of a wrong one.
                var result = hasher.VerifyHashedPassword(user, kept, password);
                return Task.FromResult<PasswordCheck>(new Verified(
                    user.Id,
                    kept,
                    result != PasswordVerificationResult.Failed,
                    upgrade: result == PasswordVerificationResult.SuccessRehashNeeded));
            },
            ct);
    }

    public async Task<Authentication> AuthenticateAsync(PasswordCheck check, CancellationToken ct)
    {
        var verified = check as Verified
            ?? throw new ArgumentException("a password is verified by this directory, and by nothing else", nameof(check));

        // No account, or none with a password: the same question is still asked of the database, of an
        // id that is nobody's, so that an e-mail nobody has is refused as an account's is.
        var id = verified.AccountId ?? Guid.Empty;

        // A refusal's commit does not wait for the write-ahead log to reach the disk. Without this, a
        // refusal that writes (the row lock of an account that exists, the failed-attempt count) waits
        // for a flush that an e-mail nobody has skips: its transaction has an id, but PostgreSQL commits
        // a transaction that wrote nothing else without waiting, whatever this setting says. That wait
        // would tell who has an account. The first statement, whatever the answer will be, so every
        // sign-in sends it; a sign-in that succeeds asks for the flush again below. The price is the
        // lockout's: a crash loses the failed attempts of its last fraction of a second, so an attacker
        // able to crash the database again and again would be given a few more guesses each time.
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("a sign-in is judged inside its transaction, and its commit waits for no flush");
        }

        await db.Database.ExecuteSqlRawAsync("SET LOCAL synchronous_commit = off", ct);

        // The row is locked until the transaction ends: sign-ins to one account are counted one by one,
        // so parallel attempts cannot all be judged against the same failed-attempt count. Locked as an
        // update that leaves the key alone, which is what follows: a row that only refers to the account
        // (a group membership) can still be written meanwhile, where FOR UPDATE would make two sign-ins
        // wait for each other.
        var matches = await db.Users
            .FromSql($"SELECT * FROM accounts.users WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(ct);
        var user = matches.FirstOrDefault();

        if (user is null || verified.AccountId is null)
        {
            await CountNothingAsync(ct);
            return default;
        }

        // The account keeps another hash than the one the password was verified against: its password
        // was changed or taken away meanwhile, or a hash of an older kind replaced by another sign-in.
        // What was verified says nothing of what is kept now, right or wrong: nothing is counted, and
        // the password is to be verified again.
        if (user.PasswordHash != verified.Hash)
        {
            return new Authentication(Account: null, VerifyAgain: true);
        }

        // The password was verified even if the account is locked, so a locked account is refused no
        // faster than a wrong password.
        if (await users.IsLockedOutAsync(user))
        {
            await CountNothingAsync(ct);
            return default;
        }

        if (!verified.Valid)
        {
            await CountFailureAsync(user, ct);
            return default;
        }

        // The account is signed in: its session is kept only once it reached the disk. Its time tells
        // nothing a refusal's could: the password was the right one.
        await db.Database.ExecuteSqlRawAsync("SET LOCAL synchronous_commit = on", ct);

        if (user.AccessFailedCount != 0)
        {
            await users.ResetAccessFailedCountAsync(user);
        }

        return new Authentication(ToAccount(user), VerifyAgain: false);
    }

    public async Task UpgradePasswordAsync(PasswordCheck check, string password, CancellationToken ct)
    {
        var verified = check as Verified
            ?? throw new ArgumentException("a password is verified by this directory, and by nothing else", nameof(check));
        if (!verified.Valid || !verified.Upgrade || verified.AccountId is not { } id)
        {
            return;
        }

        RequireNoTransaction();
        try
        {
            var hashed = await turns.RunAsync(() => Task.FromResult(hasher.HashPassword(new AppUser { Id = id }, password)), ct);

            // Kept only over the hash that was verified: a password changed meanwhile, or a sign-in sent
            // with this one that replaced it first, is left alone. The password is the same, so the
            // security stamp is too, where Identity's own sign-in would have changed it: nothing that
            // was true of the account is less so. The concurrency stamp changes, as Identity's update
            // would change it.
            await db.Users
                .Where(u => u.Id == id && u.PasswordHash == verified.Hash)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(u => u.PasswordHash, hashed)
                        .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()),
                    ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The sign-in is made: the older hash stays, and the next sign-in replaces it.
            logger.LogWarning("the older hash of an account could not be replaced: {Reason}", ex.Message);
        }
    }

    public async Task SetPasswordAsync(Guid accountId, HashedPassword password, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(accountId.ToString())
            ?? throw new InvalidOperationException("the account whose password changes no longer exists");
        user.PasswordHash = Own(password).Hash;

        // What UserManager.ChangePasswordAsync does once it has hashed: a new security stamp, saved with
        // the hash. Asked of it rather than its ChangePasswordAsync, which would verify and hash with
        // the transaction open.
        var result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("the password could not be changed: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }
    }

    /// <summary>A wrong password counted as UserManager.AccessFailedAsync counts it, through Identity's
    /// lockout store, but written as one UPDATE of the row: Identity's own save validates the user
    /// first (two queries) and wraps its UPDATE in a savepoint, a millisecond that an e-mail nobody has
    /// would not take, and that would tell who has an account until it locks. The row is locked, so no
    /// stamp needs comparing.</summary>
    private async Task CountFailureAsync(AppUser user, CancellationToken ct)
    {
        var lockout = store as IUserLockoutStore<AppUser>
            ?? throw new InvalidOperationException("Identity's store keeps no lockout");
        if (await lockout.IncrementAccessFailedCountAsync(user, ct) >= users.Options.Lockout.MaxFailedAccessAttempts)
        {
            await lockout.SetLockoutEndDateAsync(user, clock.GetUtcNow().Add(users.Options.Lockout.DefaultLockoutTimeSpan), ct);
            await lockout.ResetAccessFailedCountAsync(user, ct);
        }

        await WriteCountAsync(user.Id, user.AccessFailedCount, user.LockoutEnd, ct);
        db.Entry(user).State = EntityState.Unchanged; // written already, never saved again
    }

    /// <summary>What a refusal that counts nothing sends in place of the count: the same UPDATE, of an
    /// id that is nobody's, so that every refusal sends the same statements through the same code.</summary>
    private Task CountNothingAsync(CancellationToken ct) => WriteCountAsync(Guid.Empty, 0, null, ct);

    /// <summary>The count and the lock's end, with a new stamp as Identity's save would give it: a copy
    /// of the account read before is told it is stale.</summary>
    private Task<int> WriteCountAsync(Guid id, int failed, DateTimeOffset? lockoutEnd, CancellationToken ct)
    {
        var stamp = Guid.NewGuid().ToString();
        return db.Users
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(u => u.AccessFailedCount, failed)
                    .SetProperty(u => u.LockoutEnd, lockoutEnd)
                    .SetProperty(u => u.ConcurrencyStamp, stamp),
                ct);
    }

    private static Hashed Own(HashedPassword password) =>
        password as Hashed
            ?? throw new ArgumentException("a password is hashed by this directory, and by nothing else", nameof(password));

    /// <summary>A password is hashed and verified before the transaction, never inside one: its turn
    /// would be waited for with a connection held, and kept while the transaction waits for a lock.</summary>
    private void RequireNoTransaction()
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("a password is hashed and verified before the transaction, never inside it");
        }
    }

    public async Task LinkExternalIdentityAsync(Guid accountId, string issuer, string subject, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(accountId.ToString())
            ?? throw new InvalidOperationException("the account to link no longer exists");
        var result = await users.AddLoginAsync(user, new UserLoginInfo(issuer, subject, issuer));
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("the provider could not be linked: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }
    }

    public async Task<IReadOnlyList<string>> LinkedIssuersAsync(Guid accountId, CancellationToken ct) =>
        await db.UserLogins
            .Where(login => login.UserId == accountId)
            .Select(login => login.LoginProvider)
            .Distinct()
            .ToListAsync(ct);

    public async Task<Account?> SaveSettingsAsync(Guid accountId, InterfaceSettings settings, CancellationToken ct)
    {
        // One UPDATE of the three columns: Identity's concurrency stamp guards what Identity changes
        // (the password, the lockout), not these, so a sign-in counted at the same time never refuses it.
        var updated = await db.Users
            .Where(u => u.Id == accountId)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(u => u.InterfaceLanguage, settings.Language)
                    .SetProperty(u => u.InterfaceTheme, settings.Theme)
                    .SetProperty(u => u.InterfaceCharacter, settings.Character),
                ct);
        if (updated == 0)
        {
            return null;
        }

        return (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == accountId, ct))?.ToAccount();
    }

    public async Task<Account?> SetDisplayNameAsync(Guid accountId, string displayName, CancellationToken ct)
    {
        await db.Users
            .Where(u => u.Id == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DisplayName, displayName), ct);
        return (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == accountId, ct))?.ToAccount();
    }

    private static Account? ToAccount(AppUser? user) => user?.ToAccount();

    /// <summary>What verifying said: the account the e-mail is the one of when it has a password, the
    /// hash it kept when its password was read, whether the password was the right one, and whether that
    /// hash is of an older kind, to replace once the sign-in is let in.</summary>
    private sealed class Verified(Guid? accountId, string? hash, bool valid, bool upgrade) : PasswordCheck
    {
        public Guid? AccountId { get; } = accountId;

        public string? Hash { get; } = hash;

        public bool Valid { get; } = valid;

        public bool Upgrade { get; } = upgrade;
    }

    private sealed class Hashed(string hash) : HashedPassword
    {
        public string Hash { get; } = hash;
    }
}
