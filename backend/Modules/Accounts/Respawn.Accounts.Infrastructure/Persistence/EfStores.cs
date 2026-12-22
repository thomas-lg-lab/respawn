using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Respawn.Accounts;
using Respawn.Accounts.Ports;
using Respawn.Accounts.Infrastructure.Identity;

namespace Respawn.Accounts.Infrastructure.Persistence;

internal sealed class EfUnitOfWork(AccountsDbContext db) : IUnitOfWork
{
    /// <summary>The advisory lock every registration takes; any number, as long as it is always this one.
    /// Also the first number of each attempt's own lock, in the space of the locks named by two numbers,
    /// which is apart from the one of the locks named by one.</summary>
    internal const int RegistrationLock = 7305;

    public Task<T> RunAsync<T>(bool serialiseRegistrations, Func<Task<T>> work, CancellationToken ct)
    {
        // A transaction already under way has none of a run's retries, nor its check of a commit whose
        // answer was lost: a run never joins one.
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("a transaction is under way: a run does not join it");
        }

        return RunInTransactionAsync(serialiseRegistrations, work, ct);
    }

    private Task<T> RunInTransactionAsync<T>(bool serialiseRegistrations, Func<Task<T>> work, CancellationToken ct)
    {
        // The last attempt's transaction, and what its work returned, for when the connection is lost
        // at its commit: PostgreSQL may have committed it all the same.
        var attempt = (Id: (long?)null, Result: default(T)!);

        // The context retries on a lost connection (AccountsDbContext.Configure), which EF only allows for a
        // transaction when the whole of it can be run again: hence the delegate.
        return db.Database.CreateExecutionStrategy().ExecuteAsync(
            work,
            async (_, run, token) =>
            {
                attempt = (null, default!);
                db.ChangeTracker.Clear(); // nothing of an attempt that failed half-way
                await using var transaction = await db.Database.BeginTransactionAsync(token);
                if (serialiseRegistrations)
                {
                    // Released by PostgreSQL itself when the transaction ends, committed or not.
                    await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({(long)RegistrationLock})", token);
                }

                // The transaction's id is what asks it, after a commit whose answer was lost, whether it
                // was committed. It also names a lock of the attempt's own, held until the transaction
                // ends, which no other transaction takes: the id is unique, and fewer than 2^31
                // transactions can be under way at once.
                var id = await db.Database
                    .SqlQuery<long>(
                        $"""
                        SELECT pg_current_xact_id()::text::bigint AS "Value"
                        FROM pg_advisory_xact_lock({RegistrationLock}, (pg_current_xact_id()::text::bigint % 2147483648)::int)
                        """)
                    .SingleAsync(token);
                var result = await run();
                attempt = (id, result);
                await transaction.CommitAsync(token);
                return result;
            },
            async (_, _, token) =>
            {
                // Whether the last attempt was committed after all: run again, its work would be made
                // twice, as a registration refused for the account it has just created.
                if (attempt.Id is not { } id)
                {
                    return new ExecutionResult<T>(false, default!);
                }

                // Asked once the attempt's own lock is free: it holds it until it ends, so a commit still
                // under way on the server is waited for rather than read as "in progress", which would run
                // the work again once it lands. The statement is a transaction of its own, and lets the
                // lock go when it ends.
                var status = await db.Database
                    .SqlQuery<string?>(
                        $"""
                        SELECT pg_xact_status({id}::text::xid8) AS "Value"
                        FROM pg_advisory_xact_lock({RegistrationLock}, ({id} % 2147483648)::int)
                        """)
                    .SingleAsync(token);
                return new ExecutionResult<T>(status == "committed", attempt.Result);
            },
            ct);
    }
}

internal sealed class EfGroupDirectory(AccountsDbContext db, TimeProvider clock) : IGroupDirectory
{
    // Statements that change nothing when there is nothing to do, and that the database keeps right
    // under concurrency: the unique index on the default group and the key of a membership make a
    // second writer wait for the first, then skip.
    public async Task EnsureEveryoneInDefaultGroupAsync(string defaultGroupName, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await EnsureDefaultGroupAsync(defaultGroupName, now, ct);

        // Memberships are written in the order of the accounts' ids: two repairs at once then take
        // their rows in the same order, and neither can hold one the other waits for.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO accounts.group_memberships (group_id, user_id, joined_at)
            SELECT g.id, u.id, {now}
            FROM accounts.groups g CROSS JOIN accounts.users u
            WHERE g.is_default
              AND NOT EXISTS (SELECT 1 FROM accounts.group_memberships m WHERE m.group_id = g.id AND m.user_id = u.id)
            ORDER BY u.id
            ON CONFLICT DO NOTHING
            """,
            ct);
    }

    public async Task EnsureInDefaultGroupAsync(Guid accountId, string defaultGroupName, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await EnsureDefaultGroupAsync(defaultGroupName, now, ct);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO accounts.group_memberships (group_id, user_id, joined_at)
            SELECT g.id, {accountId}, {now}
            FROM accounts.groups g
            WHERE g.is_default
            ON CONFLICT DO NOTHING
            """,
            ct);
    }

    public Task EnsureDefaultGroupAsync(string defaultGroupName, CancellationToken ct) =>
        EnsureDefaultGroupAsync(defaultGroupName, clock.GetUtcNow(), ct);

    /// <summary>Creates the default group when it is missing while accounts exist, owned as the
    /// migration that created groups chose: the first administrator, else the oldest account. Reads no
    /// account when the group exists.</summary>
    private Task EnsureDefaultGroupAsync(string defaultGroupName, DateTimeOffset now, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        return db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO accounts.groups (id, name, owner_id, is_default, created_at)
            SELECT {id}, {defaultGroupName}, u.id, TRUE, {now}
            FROM accounts.users u
            WHERE NOT EXISTS (SELECT 1 FROM accounts.groups WHERE is_default)
            ORDER BY u.is_admin DESC, u.created_at, u.id
            LIMIT 1
            ON CONFLICT DO NOTHING
            """,
            ct);
    }
}

internal sealed class EfShareStore(AccountsDbContext db) : IShareStore
{
    public async Task<IReadOnlyDictionary<ShareScope, DateTimeOffset>> SharedAsync(Guid accountId, CancellationToken ct) =>
        await (from share in db.Shares
               join g in db.Groups on share.GroupId equals g.Id
               where share.OwnerId == accountId && g.IsDefault
               select share)
            .AsNoTracking()
            .ToDictionaryAsync(share => share.Scope, share => share.Since, ct);

    public Task ShareAsync(Guid accountId, ShareScope scope, DateTimeOffset since, CancellationToken ct) =>
        // One statement: shared twice at once, one row, the first moment.
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO accounts.shares (owner_id, group_id, scope, since)
            SELECT {accountId}, g.id, {ShareWords.Of(scope)}, {since}
            FROM accounts.groups g
            WHERE g.is_default
            ON CONFLICT DO NOTHING
            """,
            ct);

    public Task UnshareAsync(Guid accountId, ShareScope scope, CancellationToken ct) =>
        db.Shares.Where(share => share.OwnerId == accountId && share.Scope == scope).ExecuteDeleteAsync(ct);

    public async Task<SharingGroup> DefaultGroupAsync(Guid accountId, string defaultGroupName, CancellationToken ct)
    {
        var defaultGroup = await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.IsDefault, ct);
        if (defaultGroup is null)
        {
            return new SharingGroup(defaultGroupName, IsDefault: true, JoinedAt: null, []);
        }

        var members = await (from membership in db.GroupMemberships
                             join user in db.Users on membership.UserId equals user.Id
                             where membership.GroupId == defaultGroup.Id
                             orderby membership.JoinedAt, user.Id
                             select new { user.Id, user.DisplayName, membership.JoinedAt })
            .AsNoTracking()
            .ToListAsync(ct);
        var own = members.FirstOrDefault(member => member.Id == accountId);
        return new SharingGroup(
            defaultGroup.Name,
            defaultGroup.IsDefault,
            own?.JoinedAt,
            [.. members.Where(member => member.Id != accountId).Select(member => new GroupMember(member.DisplayName, member.JoinedAt))]);
    }

    public Task<DateTimeOffset?> PromptAnsweredAtAsync(Guid accountId, CancellationToken ct) =>
        db.Users.Where(user => user.Id == accountId).Select(user => user.SharePromptAnsweredAt).FirstOrDefaultAsync(ct);

    public Task AnswerPromptAsync(Guid accountId, DateTimeOffset at, CancellationToken ct) =>
        db.Users.Where(user => user.Id == accountId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.SharePromptAnsweredAt, at), ct);
}

internal sealed class EfInvitationStore(AccountsDbContext db) : IInvitationStore
{
    public async Task<NewInvitation> CreateAsync(Guid createdBy, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken ct)
    {
        var (token, hash) = Tokens.New();
        // PostgreSQL keeps microseconds: the answer says what a later read will.
        var row = new InvitationRow
        {
            Id = Guid.CreateVersion7(),
            TokenHash = hash,
            CreatedBy = createdBy,
            CreatedAt = Microseconds(now),
            ExpiresAt = Microseconds(expiresAt),
        };
        db.Invitations.Add(row);
        await db.SaveChangesAsync(ct);
        return new NewInvitation(new Invitation(row.Id, row.CreatedAt, row.ExpiresAt), token);
    }

    public async Task<IReadOnlyList<Invitation>> PendingAsync(DateTimeOffset now, CancellationToken ct) =>
        await db.Invitations.AsNoTracking()
            .Where(row => row.UsedAt == null && row.ExpiresAt > now)
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id)
            .Select(row => new Invitation(row.Id, row.CreatedAt, row.ExpiresAt))
            .ToListAsync(ct);

    public async Task<bool> RevokeAsync(Guid id, CancellationToken ct) =>
        await db.Invitations.Where(row => row.Id == id && row.UsedAt == null).ExecuteDeleteAsync(ct) > 0;

    public async Task<InvitationCheck> CheckAsync(string token, DateTimeOffset now, CancellationToken ct)
    {
        var hash = Tokens.Digest(token);
        var row = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(row => row.TokenHash == hash, ct);
        return row is null
            ? new InvitationCheck(InvitationState.Unknown, null)
            : new InvitationCheck(StateOf(row, now), row.ExpiresAt);
    }

    public async Task<InvitationState> ConsumeAsync(string token, Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        var hash = Tokens.Digest(token);
        // One statement: of two uses at once, the second finds it used.
        var taken = await db.Invitations
            .Where(row => row.TokenHash == hash && row.UsedAt == null && row.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.UsedAt, now).SetProperty(row => row.UsedBy, accountId), ct);
        if (taken > 0)
        {
            return InvitationState.Valid;
        }

        // Not taken: whatever a second read says, this use did not take it. Should it say valid (a use
        // that took it between the two, then rolled back), it is used as far as this one is concerned.
        var state = (await CheckAsync(token, now, ct)).State;
        return state == InvitationState.Valid ? InvitationState.Used : state;
    }

    public Task<int> DeleteEndedAsync(DateTimeOffset expiredBefore, CancellationToken ct) =>
        db.Invitations
            .Where(row => (row.UsedAt == null && row.ExpiresAt < expiredBefore) || (row.UsedAt != null && row.UsedBy == null))
            .ExecuteDeleteAsync(ct);

    private static DateTimeOffset Microseconds(DateTimeOffset moment) =>
        moment.AddTicks(-(moment.Ticks % (TimeSpan.TicksPerMillisecond / 1000)));

    private static InvitationState StateOf(InvitationRow row, DateTimeOffset now) =>
        row.UsedAt is not null ? InvitationState.Used
        : row.ExpiresAt <= now ? InvitationState.Expired
        : InvitationState.Valid;
}

internal sealed class EfInstanceSettings(AccountsDbContext db) : IInstanceSettings
{
    public async Task<bool> GetFlagAsync(string key, bool fallback, CancellationToken ct)
    {
        var setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, ct);
        return setting is null ? fallback : setting.Value == "true";
    }

    public Task SetFlagAsync(string key, bool value, CancellationToken ct) =>
        // One statement: two administrators pressing at once leave one row, the last word.
        db.Database.ExecuteSqlAsync(
            $"INSERT INTO accounts.settings (key, value) VALUES ({key}, {(value ? "true" : "false")}) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
            ct);
}

internal sealed class EfSessionStore(AccountsDbContext db, TimeProvider clock) : ISessionStore
{
    public async Task<string> OpenAsync(Guid accountId, DateTimeOffset expiresAt, CancellationToken ct)
    {
        var (token, hash) = Tokens.New();
        var now = clock.GetUtcNow();
        db.Sessions.Add(new Session
        {
            Id = Guid.CreateVersion7(),
            UserId = accountId,
            TokenHash = hash,
            CreatedAt = now,
            ExpiresAt = expiresAt,
        });
        await db.SaveChangesAsync(ct);
        return token;
    }

    public Task<int> CloseExpiredAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return db.Sessions.Where(s => s.ExpiresAt < now).ExecuteDeleteAsync(ct);
    }

    public async Task<Account?> FindAccountAsync(string token, CancellationToken ct)
    {
        var hash = Tokens.Digest(token);
        var now = clock.GetUtcNow();
        // Only the columns an account is made of, and whether it has a password: not the hash itself nor
        // the rest of Identity's row, on a lookup every signed-in request makes.
        var found = await (
            from session in db.Sessions
            where session.TokenHash == hash && session.ExpiresAt > now
            join account in db.Users on session.UserId equals account.Id
            select new
            {
                User = new AppUser
                {
                    Id = account.Id,
                    Email = account.Email,
                    DisplayName = account.DisplayName,
                    IsAdmin = account.IsAdmin,
                    InterfaceLanguage = account.InterfaceLanguage,
                    InterfaceTheme = account.InterfaceTheme,
                    InterfaceCharacter = account.InterfaceCharacter,
                },
                HasPassword = account.PasswordHash != null,
            }).FirstOrDefaultAsync(ct);
        return found is null ? null : found.User.ToAccount() with { HasPassword = found.HasPassword };
    }

    public async Task CloseAsync(string token, CancellationToken ct)
    {
        var hash = Tokens.Digest(token);
        await db.Sessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync(ct);
    }

    public Task<int> CloseOthersAsync(Guid accountId, string kept, CancellationToken ct)
    {
        var hash = Tokens.Digest(kept);
        var now = clock.GetUtcNow();
        // The open ones only: an expired session signs nobody in, and is the upkeep's to delete.
        return db.Sessions
            .Where(s => s.UserId == accountId && s.TokenHash != hash && s.ExpiresAt > now)
            .ExecuteDeleteAsync(ct);
    }
}

internal sealed class EfApiTokenStore(AccountsDbContext db) : IApiTokenStore
{
    public async Task<NewApiToken> CreateAsync(
        Guid accountId, string name, DateTimeOffset createdAt, DateTimeOffset? expiresAt, CancellationToken ct)
    {
        var (random, _) = Tokens.New();
        var secret = ApiTokenRules.Prefix + random;
        var row = new ApiTokenRow
        {
            Id = Guid.CreateVersion7(),
            UserId = accountId,
            Name = name,
            TokenHash = Tokens.Digest(secret),
            Hint = ApiTokenRules.HintOf(secret),
            CreatedAt = createdAt,
            ExpiresAt = expiresAt,
        };
        db.ApiTokens.Add(row);
        await db.SaveChangesAsync(ct);
        return new NewApiToken(ToToken(row), secret);
    }

    public Task<int> CountAsync(Guid accountId, CancellationToken ct) =>
        db.ApiTokens.CountAsync(t => t.UserId == accountId, ct);

    public async Task<IReadOnlyList<ApiToken>> ListAsync(Guid accountId, DateTimeOffset now, CancellationToken ct) =>
        [.. (await db.ApiTokens.AsNoTracking()
            .Where(t => t.UserId == accountId && (t.ExpiresAt == null || t.ExpiresAt > now))
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .ToListAsync(ct)).Select(ToToken)];

    public async Task<bool> DeleteAsync(Guid accountId, Guid tokenId, CancellationToken ct) =>
        await db.ApiTokens.Where(t => t.UserId == accountId && t.Id == tokenId).ExecuteDeleteAsync(ct) > 0;

    public async Task<Account?> FindAccountAsync(string secret, DateTimeOffset now, CancellationToken ct)
    {
        var hash = Tokens.Digest(secret);
        // As for a session: only the columns an account is made of, on a lookup every request of the token makes.
        var found = await (
            from token in db.ApiTokens
            where token.TokenHash == hash && (token.ExpiresAt == null || token.ExpiresAt > now)
            join account in db.Users on token.UserId equals account.Id
            select new
            {
                token.Id,
                token.LastUsedAt,
                User = new AppUser
                {
                    Id = account.Id,
                    Email = account.Email,
                    DisplayName = account.DisplayName,
                    IsAdmin = account.IsAdmin,
                    InterfaceLanguage = account.InterfaceLanguage,
                    InterfaceTheme = account.InterfaceTheme,
                    InterfaceCharacter = account.InterfaceCharacter,
                },
                HasPassword = account.PasswordHash != null,
            }).FirstOrDefaultAsync(ct);
        if (found is null)
        {
            return null;
        }

        if (found.LastUsedAt is not { } last || now - last >= ApiTokenRules.UseRecordedEvery)
        {
            await db.ApiTokens.Where(t => t.Id == found.Id).ExecuteUpdateAsync(set => set.SetProperty(t => t.LastUsedAt, now), ct);
        }

        return found.User.ToAccount() with { HasPassword = found.HasPassword };
    }

    public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken ct) =>
        db.ApiTokens.Where(t => t.ExpiresAt != null && t.ExpiresAt <= now).ExecuteDeleteAsync(ct);

    public Task DeleteAllAsync(Guid accountId, CancellationToken ct) =>
        db.ApiTokens.Where(t => t.UserId == accountId).ExecuteDeleteAsync(ct);

    private static ApiToken ToToken(ApiTokenRow row) =>
        new(row.Id, row.Name, row.Hint, row.CreatedAt, row.ExpiresAt, row.LastUsedAt);
}
