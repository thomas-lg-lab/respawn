using Respawn.Accounts;

namespace Respawn.Accounts.Ports;

public interface IUnitOfWork
{
    /// <summary>Runs the work in one transaction, committed when it returns and rolled back when it
    /// throws. The work may run again from the start when the connection is lost on the way: it must
    /// only touch the database. It is refused inside a transaction already under way, a run's included:
    /// no use case of Accounts runs one inside another, where Games' unit of work joins the run under
    /// way.</summary>
    /// <param name="serialiseRegistrations">One registration at a time until the transaction ends, so
    /// two simultaneous first registrations cannot both pass the check and become administrator.</param>
    /// <param name="work">What the transaction holds.</param>
    /// <param name="ct">Cancels the request.</param>
    Task<T> RunAsync<T>(bool serialiseRegistrations, Func<Task<T>> work, CancellationToken ct);
}

/// <summary>What verifying a sign-in's password said, before the sign-in's transaction. The use case
/// only carries it from <see cref="IUserDirectory.CheckPasswordAsync"/> to
/// <see cref="IUserDirectory.AuthenticateAsync"/>: it says nothing here, the directory makes it and
/// takes back none but its own, so nothing else can say that a password was the right one.</summary>
public abstract class PasswordCheck
{
}

/// <summary>A password hashed for an account about to be created, or about to change its own, before the
/// transaction. Made by <see cref="IUserDirectory.HashPasswordAsync"/>, and <see cref="IUserDirectory.CreateAsync"/>
/// and <see cref="IUserDirectory.SetPasswordAsync"/> take none but the directory's own: nothing else can have a text kept as a hash.</summary>
public abstract class HashedPassword
{
}

/// <summary>What a sign-in's transaction answered: the account signed in, or none. And whether the
/// password is to be verified again: the account keeps another hash than the one it was verified
/// against, and nothing was counted.</summary>
public readonly record struct Authentication(Account? Account, bool VerifyAgain);

public interface IUserDirectory
{
    Task<bool> AnyAsync(CancellationToken ct);

    Task<Account?> FindByEmailAsync(string email, CancellationToken ct);

    Task<Account?> FindByExternalIdentityAsync(string issuer, string subject, CancellationToken ct);

    /// <summary>Creates the account; without a password it only signs in through a provider. It is in
    /// no group yet: the caller restores the rule of <see cref="IGroupDirectory"/> in the same
    /// transaction.</summary>
    /// <exception cref="AccountException">The e-mail is already used.</exception>
    Task<Account> CreateAsync(string? email, string displayName, HashedPassword? password, bool isAdmin, CancellationToken ct);

    /// <summary>Hashes the password of an account to create, or the new one of an account, once the rules for a password accept it
    /// for an account of this e-mail and name. Passwords are hashed and verified a few
    /// at a time, each taking tens of megabytes on purpose, and the others wait their turn: so this
    /// is asked before the transaction and refused inside one. What waits holds no transaction, no
    /// database connection and no lock, however many wait.</summary>
    /// <exception cref="AccountException">The password is refused.</exception>
    Task<HashedPassword> HashPasswordAsync(string email, string displayName, string password, CancellationToken ct);

    /// <summary>Verifies the password of a sign-in against what the account of this e-mail keeps, and
    /// against a hash of a password nobody knows when there is no such account or it has no password:
    /// a wrong e-mail costs what a wrong password costs. Asked before the transaction and refused
    /// inside one, like <see cref="HashPasswordAsync"/>.</summary>
    Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken ct);

    /// <summary>The account a verified password signs in, or none, inside the sign-in's transaction:
    /// the failed attempts of one account are counted one by one. A locked account is refused like a
    /// wrong password. A password verified against a hash the account no longer keeps says nothing:
    /// it is to be verified again, before another transaction.</summary>
    Task<Authentication> AuthenticateAsync(PasswordCheck check, CancellationToken ct);

    /// <summary>Once a sign-in is let in and its transaction committed: replaces a hash of an older kind
    /// with the password hashed as passwords are today, unless the account keeps another hash by then.
    /// Paid only by a sign-in that succeeded, which its answer tells anyway: a refusal costs the same
    /// whatever the password and whether the account is locked. Asked outside any transaction; never
    /// throws for what it could not write, which the next sign-in tries again.</summary>
    Task UpgradePasswordAsync(PasswordCheck check, string password, CancellationToken ct);

    /// <summary>Replaces the account's password, inside the transaction that proved the one it had
    /// (<see cref="AuthenticateAsync"/>): what changes with a password changes with it.</summary>
    Task SetPasswordAsync(Guid accountId, HashedPassword password, CancellationToken ct);

    Task LinkExternalIdentityAsync(Guid accountId, string issuer, string subject, CancellationToken ct);

    /// <summary>The issuers of the identities linked to the account, each once.</summary>
    Task<IReadOnlyList<string>> LinkedIssuersAsync(Guid accountId, CancellationToken ct);

    /// <summary>Replaces the account's settings and answers the account as it now is; null when the
    /// account no longer exists.</summary>
    Task<Account?> SaveSettingsAsync(Guid accountId, InterfaceSettings settings, CancellationToken ct);

    /// <summary>Replaces the account's display name and answers the account as it now is; null when the
    /// account no longer exists.</summary>
    Task<Account?> SetDisplayNameAsync(Guid accountId, string displayName, CancellationToken ct);
}

/// <summary>Groups are sharing scopes: what an account makes visible, it shares with a group, never with
/// the instance as a whole.</summary>
public interface IGroupDirectory
{
    /// <summary>Makes the rule true again, whatever broke it: the instance has one default group, and
    /// every account is a member of it. A default group that is missing while accounts exist is created
    /// under this name and owned by the first administrator. Changes nothing when the rule already
    /// holds, and may be asked by several callers at once. Reads every account: asked on a schedule,
    /// never by a sign-in.</summary>
    Task EnsureEveryoneInDefaultGroupAsync(string defaultGroupName, CancellationToken ct);

    /// <summary>The same rule for one account, asked when it is created: the default group exists, created
    /// as above when it is missing, and this account is a member of it. Reads no other account's
    /// membership.</summary>
    Task EnsureInDefaultGroupAsync(Guid accountId, string defaultGroupName, CancellationToken ct);

    /// <summary>The default group exists, created as above when it is missing; no membership is written,
    /// and no account is read when the group exists.</summary>
    Task EnsureDefaultGroupAsync(string defaultGroupName, CancellationToken ct);
}

/// <summary>Who shares what, kept next to the groups: a share is a scope of one account's, shared with
/// one group. Today the default group is the only one.</summary>
public interface IShareStore
{
    /// <summary>The scopes the account shares with the default group, each with when it started.</summary>
    Task<IReadOnlyDictionary<ShareScope, DateTimeOffset>> SharedAsync(Guid accountId, CancellationToken ct);

    /// <summary>Shares the scope with the default group from <paramref name="since"/>. Sharing it again
    /// keeps the first moment. An account missing from the group still shares with it, and is put back in
    /// it by the schedule (<see cref="IGroupDirectory.EnsureEveryoneInDefaultGroupAsync"/>). The group must
    /// exist: where it is missing, nothing is shared.</summary>
    Task ShareAsync(Guid accountId, ShareScope scope, DateTimeOffset since, CancellationToken ct);

    /// <summary>Stops sharing the scope with any group. Nothing to do when it was private.</summary>
    Task UnshareAsync(Guid accountId, ShareScope scope, CancellationToken ct);

    /// <summary>The default group as the account sees it: the other members in the order they joined, and
    /// when the account joined. Named <paramref name="defaultGroupName"/> while it does not exist yet.</summary>
    Task<SharingGroup> DefaultGroupAsync(Guid accountId, string defaultGroupName, CancellationToken ct);

    /// <summary>When the account last answered "share your library?", or never.</summary>
    Task<DateTimeOffset?> PromptAnsweredAtAsync(Guid accountId, CancellationToken ct);

    Task AnswerPromptAsync(Guid accountId, DateTimeOffset at, CancellationToken ct);
}

/// <summary>The invitations, kept by the digest of their token.</summary>
public interface IInvitationStore
{
    /// <summary>Makes an invitation and answers its token, which is not kept.</summary>
    Task<NewInvitation> CreateAsync(Guid createdBy, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken ct);

    /// <summary>The invitations still to be used at <paramref name="now"/>, the oldest first.</summary>
    Task<IReadOnlyList<Invitation>> PendingAsync(DateTimeOffset now, CancellationToken ct);

    /// <summary>Takes back an invitation nobody used; false when there is no such one.</summary>
    Task<bool> RevokeAsync(Guid id, CancellationToken ct);

    Task<InvitationCheck> CheckAsync(string token, DateTimeOffset now, CancellationToken ct);

    /// <summary>Marks the invitation used by <paramref name="accountId"/> if it is still valid at
    /// <paramref name="now"/>, in one statement: of two uses at once, one only. Answers what the token was
    /// worth: <see cref="InvitationState.Valid"/> when this use took it.</summary>
    Task<InvitationState> ConsumeAsync(string token, Guid accountId, DateTimeOffset now, CancellationToken ct);

    /// <summary>Deletes the invitations that will never let anyone in and say nothing any more: unused and
    /// expired before <paramref name="expiredBefore"/>, or used by an account that is gone. Says how many.</summary>
    Task<int> DeleteEndedAsync(DateTimeOffset expiredBefore, CancellationToken ct);
}

public interface IInstanceSettings
{
    Task<bool> GetFlagAsync(string key, bool fallback, CancellationToken ct);

    Task SetFlagAsync(string key, bool value, CancellationToken ct);
}

public interface ISessionStore
{
    /// <summary>Opens a session and returns its token, which is only ever stored hashed.</summary>
    Task<string> OpenAsync(Guid accountId, DateTimeOffset expiresAt, CancellationToken ct);

    Task<Account?> FindAccountAsync(string token, CancellationToken ct);

    Task CloseAsync(string token, CancellationToken ct);

    /// <summary>Deletes every open session of the account but the one <paramref name="kept"/> opened, and says
    /// how many: what a "sign out everywhere else" does, and a change of password. The expired ones
    /// are left to <see cref="CloseExpiredAsync"/>: they sign nobody in, and are not counted.</summary>
    Task<int> CloseOthersAsync(Guid accountId, string kept, CancellationToken ct);

    /// <summary>Deletes the sessions that have expired, and says how many. An expired session is never
    /// taken for a signed-in one, deleted or not: this only keeps the table small.</summary>
    Task<int> CloseExpiredAsync(CancellationToken ct);
}

/// <summary>Where the public API's tokens are kept, their secrets hashed.</summary>
public interface IApiTokenStore
{
    /// <summary>Keeps a new token and tells its secret, which is only ever stored hashed.</summary>
    Task<NewApiToken> CreateAsync(Guid accountId, string name, DateTimeOffset createdAt, DateTimeOffset? expiresAt, CancellationToken ct);

    /// <summary>How many tokens the account has, the expired ones not yet deleted included.</summary>
    Task<int> CountAsync(Guid accountId, CancellationToken ct);

    /// <summary>The account's tokens that have not expired at <paramref name="now"/>, the last made first.</summary>
    Task<IReadOnlyList<ApiToken>> ListAsync(Guid accountId, DateTimeOffset now, CancellationToken ct);

    /// <summary>Deletes a token of the account; false when it has none of that id.</summary>
    Task<bool> DeleteAsync(Guid accountId, Guid tokenId, CancellationToken ct);

    /// <summary>The account of the token whose secret this is, when it has not expired at <paramref name="now"/>,
    /// noting that it was used then (<see cref="ApiTokenRules.UseRecordedEvery"/>).</summary>
    Task<Account?> FindAccountAsync(string secret, DateTimeOffset now, CancellationToken ct);

    /// <summary>Deletes the tokens expired at <paramref name="now"/>, and says how many.</summary>
    Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken ct);

    /// <summary>Deletes every token of the account: what a change of password and a "sign out everywhere else"
    /// do with its sessions.</summary>
    Task DeleteAllAsync(Guid accountId, CancellationToken ct);
}
