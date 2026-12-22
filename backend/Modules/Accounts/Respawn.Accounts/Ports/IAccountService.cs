using Respawn.Accounts;

namespace Respawn.Accounts.Ports;

/// <summary>The account use cases. Every refusal is an <see cref="AccountException"/>.</summary>
public interface IAccountService
{
    Task<SignInOptions> GetSignInOptionsAsync(CancellationToken ct);

    /// <summary>Creates a local account and signs in. With an <paramref name="invitation"/>, while
    /// registration is closed too: the invitation is used by this account, in the same transaction. Where
    /// registration is open, an invitation that lets nobody in changes nothing.</summary>
    Task<SignedIn> RegisterAsync(string email, string displayName, string password, string? invitation, CancellationToken ct);

    Task<SignedIn> LoginAsync(string email, string password, CancellationToken ct);

    /// <summary>Signs in as someone a provider has proven: the account their identity is linked to, or a
    /// new one where registration allows it, the provider creates accounts, or an <paramref name="invitation"/>
    /// lets it in (used only when an account is created). Proving them is the caller's work (the OpenID
    /// Connect exchange is an inbound adapter's, done by a library).</summary>
    Task<SignedIn> SignInWithProviderAsync(OidcProvider provider, ExternalIdentity identity, string? invitation, CancellationToken ct);

    /// <summary>Links an identity a provider has proven to an account, which then signs in with that
    /// provider too. Linking it again to the same account changes nothing.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.ProviderLinkedElsewhere"/>.</exception>
    Task LinkProviderAsync(Guid accountId, ExternalIdentity identity, CancellationToken ct);

    /// <summary>The instance's providers, in the order of the settings, each saying whether the account is
    /// linked to it.</summary>
    Task<IReadOnlyList<AccountProvider>> GetProvidersAsync(Guid accountId, CancellationToken ct);

    Task<Account?> FindSignedInAsync(string? sessionToken, CancellationToken ct);

    /// <summary>Keeps the settings of the interface on the account, in place of the ones it had; null
    /// when the account no longer exists.</summary>
    Task<Account?> SaveSettingsAsync(Guid accountId, InterfaceSettings settings, CancellationToken ct);

    /// <summary>Gives the account the name the other members see it by, which another account may have
    /// too; null when the account no longer exists.</summary>
    Task<Account?> SetDisplayNameAsync(Guid accountId, string displayName, CancellationToken ct);

    /// <summary>Opens registration to anyone, or closes it, as <paramref name="actor"/>, the signed-in
    /// account. Closed, the providers that create accounts still do.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.Forbidden"/>: not an administrator.</exception>
    Task SetRegistrationOpenAsync(Account actor, bool open, CancellationToken ct);

    /// <summary>Makes an invitation, as <paramref name="actor"/>, valid for a few days.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.Forbidden"/>: not an administrator.</exception>
    Task<NewInvitation> CreateInvitationAsync(Account actor, CancellationToken ct);

    /// <summary>The invitations still to be used, as <paramref name="actor"/>.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.Forbidden"/>: not an administrator.</exception>
    Task<IReadOnlyList<Invitation>> GetInvitationsAsync(Account actor, CancellationToken ct);

    /// <summary>Takes back an invitation nobody used, as <paramref name="actor"/>.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.Forbidden"/>, or
    /// <see cref="AccountError.InvitationUnknown"/>: none such, or used already.</exception>
    Task RevokeInvitationAsync(Account actor, Guid id, CancellationToken ct);

    /// <summary>When a valid invitation expires; refused with why it is not valid.</summary>
    Task<DateTimeOffset> CheckInvitationAsync(string token, CancellationToken ct);

    Task LogoutAsync(string? sessionToken, CancellationToken ct);

    /// <summary>Closes every other session of <paramref name="account"/>, the one <paramref name="sessionToken"/>
    /// signed in, which stays open, and revokes its API tokens; says how many sessions were closed.</summary>
    Task<int> SignOutElsewhereAsync(Account account, string sessionToken, CancellationToken ct);

    /// <summary>Replaces the local password of <paramref name="account"/>, once <paramref name="currentPassword"/>
    /// is proven as at a sign-in: a wrong one is counted toward the lock, and a locked account is refused.
    /// Closes every other session of the account and revokes its API tokens in the same transaction; the one
    /// <paramref name="sessionToken"/> signed in stays open.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.WeakPassword"/>,
    /// <see cref="AccountError.NoPassword"/>, or <see cref="AccountError.InvalidCredentials"/>.</exception>
    Task ChangePasswordAsync(Account account, string sessionToken, string currentPassword, string newPassword, CancellationToken ct);

    /// <summary>What the instance does on a schedule rather than at each sign-in, as it reads every
    /// session or every account: deletes the expired sessions, puts every account in the default
    /// group, which one created by something that knows no groups may be missing from, and deletes the
    /// invitations that ended (unused and expired for a month, or used by an account that is gone). Says how many
    /// sessions were deleted.</summary>
    Task<int> KeepUpAsync(CancellationToken ct);
}
