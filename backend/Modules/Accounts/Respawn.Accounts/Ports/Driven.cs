using Respawn.Accounts;

namespace Respawn.Accounts.Ports;

public interface IUnitOfWork
{
    /// <summary>Runs the work in one transaction, committed when it returns and rolled back when it
    /// throws. The work may run again from the start when the connection is lost on the way: it must
    /// only touch the database.</summary>
    /// <param name="serialiseRegistrations">One registration at a time until the transaction ends, so
    /// two simultaneous first registrations cannot both pass the check and become administrator.</param>
    /// <param name="work">What the transaction holds.</param>
    /// <param name="ct">Cancels the request.</param>
    Task<T> RunAsync<T>(bool serialiseRegistrations, Func<Task<T>> work, CancellationToken ct);
}

/// <summary>What verifying a sign-in's password said, before the sign-in's transaction. The use case
/// only carries it from <see cref="IUserDirectory.CheckPasswordAsync"/> to
/// <see cref="IUserDirectory.AuthenticateAsync"/>: what it holds is the directory's.</summary>
public sealed class PasswordCheck(Guid? accountId, string? stamp, bool valid, string? rehashed)
{
    /// <summary>The account the e-mail is the one of, when it has a password; null otherwise.</summary>
    public Guid? AccountId { get; } = accountId;

    /// <summary>The stamp the account carried when its password was read: it changes with the password.</summary>
    public string? Stamp { get; } = stamp;

    public bool Valid { get; } = valid;

    /// <summary>The password hashed as passwords are today, when the hash kept is of an older kind.</summary>
    public string? Rehashed { get; } = rehashed;
}

/// <summary>A password hashed for an account about to be created, before its transaction. Made by
/// <see cref="IUserDirectory.HashPasswordAsync"/> and by nothing else: what it holds is kept as it is.</summary>
public sealed class HashedPassword(string hash)
{
    public string Hash { get; } = hash;
}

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

    /// <summary>Hashes the password of an account to create. Passwords are hashed and verified a few
    /// at a time, each taking tens of megabytes on purpose, and the others wait their turn: so this
    /// is asked before the transaction and refused inside one. What waits holds no transaction, no
    /// database connection and no lock, however many wait.</summary>
    /// <exception cref="AccountException">The password is refused.</exception>
    Task<HashedPassword> HashPasswordAsync(string password, CancellationToken ct);

    /// <summary>Verifies the password of a sign-in against what the account of this e-mail keeps, and
    /// against a hash of a password nobody knows when there is no such account or it has no password:
    /// a wrong e-mail costs what a wrong password costs. Asked before the transaction and refused
    /// inside one, like <see cref="HashPasswordAsync"/>.</summary>
    Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken ct);

    /// <summary>The account a verified password signs in, or null, inside the sign-in's transaction:
    /// the failed attempts of one account are counted one by one. A locked account is refused like a
    /// wrong password, and so is a password verified before the account's password changed.</summary>
    Task<Account?> AuthenticateAsync(PasswordCheck check, CancellationToken ct);

    Task LinkExternalIdentityAsync(Guid accountId, string issuer, string subject, CancellationToken ct);

    /// <summary>The issuers of the identities linked to the account, each once.</summary>
    Task<IReadOnlyList<string>> LinkedIssuersAsync(Guid accountId, CancellationToken ct);

    /// <summary>Replaces the account's settings and answers the account as it now is; null when the
    /// account no longer exists.</summary>
    Task<Account?> SaveSettingsAsync(Guid accountId, InterfaceSettings settings, CancellationToken ct);
}

/// <summary>Groups are sharing scopes: what an account makes visible, it shares with a group, never with
/// the instance as a whole.</summary>
public interface IGroupDirectory
{
    /// <summary>Makes the rule true again, whatever broke it: the instance has one default group, and
    /// every account is a member of it. A default group that is missing while accounts exist is created
    /// under this name and owned by the first administrator. Changes nothing when the rule already
    /// holds, and may be asked by several requests at once.</summary>
    Task EnsureEveryoneInDefaultGroupAsync(string defaultGroupName, CancellationToken ct);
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
}
