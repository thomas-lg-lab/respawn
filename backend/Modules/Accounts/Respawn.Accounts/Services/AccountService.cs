using System.Text.RegularExpressions;
using Respawn.Accounts;
using Respawn.Accounts.Ports;

namespace Respawn.Accounts.Services;

/// <summary>Account rules: who may register, how a sign-in becomes a session. Thin on purpose: hashing,
/// lockout and the OpenID Connect exchange belong to the adapters and their libraries.</summary>
public sealed partial class AccountService(
    IUnitOfWork unitOfWork,
    IUserDirectory users,
    IGroupDirectory groups,
    IInstanceSettings settings,
    ISessionStore sessions,
    IInvitationStore invitations,
    AccountOptions options,
    TimeProvider clock) : IAccountService
{
    /// <summary>The longest e-mail address there is: 64 characters, an @, 255 more.</summary>
    private const int EmailMaxLength = 320;

    internal const string DefaultGroupName = "Everyone";

    /// <summary>How many times a password is verified at most: again when the account's
    /// password was written between the verification and the transaction.</summary>
    private const int VerificationsAtMost = 3;

    /// <summary>How long an invitation lets someone in.</summary>
    private const int InvitationDays = 7;

    /// <summary>How long an invitation nobody used is kept once expired: its link then says that it
    /// expired, rather than that it never was.</summary>
    private const int ExpiredInvitationKeptDays = 30;

    public async Task<SignInOptions> GetSignInOptionsAsync(CancellationToken ct)
    {
        var firstAccount = await IsFirstAccountAsync(ct);
        return new(
            await settings.GetFlagAsync(InstanceFlags.LocalSignIn, true, ct),
            await RegistrationAllowedAsync(firstAccount, ct),
            firstAccount,
            options.PasswordMinLength,
            options.OidcProviders);
    }

    public async Task<SignedIn> RegisterAsync(string email, string displayName, string password, string? invitation, CancellationToken ct)
    {
        var address = NormaliseEmail(email);
        if (!EmailShape().IsMatch(address))
        {
            throw new AccountException(AccountError.InvalidEmail);
        }

        if (password.Length < options.PasswordMinLength)
        {
            throw new AccountException(AccountError.WeakPassword);
        }

        // What needs no hash is refused before one is asked for, and so waits for no turn to hash. The
        // password is hashed before the transaction: a registration that waits for its turn holds
        // neither a connection nor the lock every registration takes.
        // An invitation is asked of only where registration would refuse the account: where it is open, one
        // that lets nobody in changes nothing.
        if (invitation is not null && !await RegistrationAllowedAsync(ct))
        {
            await RefuseInvitationAsync(invitation, ct);
        }

        await RefuseRegistrationAsync(address, invited: invitation is not null, ct);
        var hashed = await users.HashPasswordAsync(address, displayName.Trim(), password, ct);

        return await unitOfWork.RunAsync(
            serialiseRegistrations: true,
            async () =>
            {
                // Asked again where registrations go one at a time: only there is the answer the last word.
                var allowed = await RegistrationAllowedAsync(ct);
                await RefuseRegistrationAsync(address, invited: invitation is not null, ct);
                var account = await CreateAccountAsync(address, displayName.Trim(), hashed, ct);
                if (invitation is not null)
                {
                    await UseInvitationAsync(invitation, account, required: !allowed, ct);
                }

                return await OpenSessionAsync(account, ct);
            },
            ct);
    }

    public async Task<SignedIn> LoginAsync(string email, string password, CancellationToken ct)
    {
        if (!await settings.GetFlagAsync(InstanceFlags.LocalSignIn, true, ct))
        {
            throw new AccountException(AccountError.LocalSignInDisabled);
        }

        var (signedIn, check) = await VerifiedAsync(NormaliseEmail(email), password, account => OpenSessionAsync(account, ct), ct);
        await users.UpgradePasswordAsync(check, password, ct);
        return signedIn;
    }

    public async Task ChangePasswordAsync(Account account, string sessionToken, string currentPassword, string newPassword, CancellationToken ct)
    {
        if (account.Email is not { } email || !account.HasPassword)
        {
            throw new AccountException(AccountError.NoPassword);
        }

        if (newPassword.Length < options.PasswordMinLength)
        {
            throw new AccountException(AccountError.WeakPassword);
        }

        // Hashed before the transaction, as a registration's is, and before the current password is
        // judged, which only the transaction does: a wrong one costs what the right one costs.
        var hashed = await users.HashPasswordAsync(email, account.DisplayName, newPassword, ct);
        await VerifiedAsync(
            NormaliseEmail(email),
            currentPassword,
            async verified =>
            {
                await users.SetPasswordAsync(verified.Id, hashed, ct);
                return await sessions.CloseOthersAsync(verified.Id, sessionToken, ct);
            },
            ct);
    }

    /// <summary>Judges a password as a sign-in does, a wrong one counted and a locked account refused, and
    /// runs <paramref name="letIn"/> in the transaction that let the account in, its row still locked.
    /// Answers what verifying said too, for <see cref="IUserDirectory.UpgradePasswordAsync"/>.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.InvalidCredentials"/>.</exception>
    private async Task<(T Result, PasswordCheck Check)> VerifiedAsync<T>(
        string address, string password, Func<Account, Task<T>> letIn, CancellationToken ct)
    {
        // The password is verified before the transaction, never inside it: a sign-in that waits for
        // its turn to verify, or that verifies, holds no connection and no lock on the account. So
        // however many are sent together, to one account or to many, they leave the database to the
        // other requests, and none keeps a turn while it waits for another's transaction.
        for (var verification = 1; ; verification++)
        {
            var check = await users.CheckPasswordAsync(address, password, ct);
            var (account, result, verifyAgain) = await unitOfWork.RunAsync<(Account? Account, T? Result, bool VerifyAgain)>(
                serialiseRegistrations: false,
                async () =>
                {
                    // A refusal returns instead of throwing, so that the failed-attempt count is committed.
                    var answer = await users.AuthenticateAsync(check, ct);
                    return (answer.Account, answer.Account is null ? default : await letIn(answer.Account), answer.VerifyAgain);
                },
                ct);
            if (account is not null)
            {
                return (result!, check);
            }

            // The account's password was written while this one was verified against the one before:
            // verified again, against what the account keeps now. A few times, then refused.
            if (!verifyAgain || verification == VerificationsAtMost)
            {
                throw new AccountException(AccountError.InvalidCredentials);
            }
        }
    }

    public Task<SignedIn> SignInWithProviderAsync(OidcProvider provider, ExternalIdentity identity, string? invitation, CancellationToken ct) =>
        unitOfWork.RunAsync(
            serialiseRegistrations: true,
            async () =>
            {
                var account = await users.FindByExternalIdentityAsync(identity.Issuer, identity.Subject, ct);
                if (account is null)
                {
                    // Asked before the account exists: after, it would be one of the accounts.
                    var allowed = provider.CreatesAccounts || await RegistrationAllowedAsync(ct);
                    if (invitation is not null && !allowed)
                    {
                        // Held unchecked by whoever asked: where it alone lets the account in, one that
                        // lets nobody in is refused before anything is asked of the identity's e-mail,
                        // which would say whether an account has it.
                        await RefuseInvitationAsync(invitation, ct);
                    }

                    account = await CreateFromProviderAsync(provider, identity, invited: invitation is not null, ct);
                    await users.LinkExternalIdentityAsync(account.Id, identity.Issuer, identity.Subject, ct);
                    if (invitation is not null)
                    {
                        // Used only by an account it creates: someone who has one already keeps it. Required
                        // only where nothing else lets the account in.
                        await UseInvitationAsync(invitation, account, required: !allowed, ct);
                    }
                }

                return await OpenSessionAsync(account, ct);
            },
            ct);

    public Task LinkProviderAsync(Guid accountId, ExternalIdentity identity, CancellationToken ct) =>
        unitOfWork.RunAsync(
            serialiseRegistrations: true,
            async () =>
            {
                var linked = await users.FindByExternalIdentityAsync(identity.Issuer, identity.Subject, ct);
                if (linked is null)
                {
                    await users.LinkExternalIdentityAsync(accountId, identity.Issuer, identity.Subject, ct);
                }
                else if (linked.Id != accountId)
                {
                    // One identity, one account: moving it would take a way in away from its owner.
                    throw new AccountException(AccountError.ProviderLinkedElsewhere);
                }

                return true;
            },
            ct);

    public async Task<IReadOnlyList<AccountProvider>> GetProvidersAsync(Guid accountId, CancellationToken ct)
    {
        if (options.OidcProviders.Count == 0)
        {
            return [];
        }

        // An identity is kept under the configured issuer (see ExternalIdentity), so the two compare as written.
        var linked = await users.LinkedIssuersAsync(accountId, ct);
        return [.. options.OidcProviders.Select(provider => new AccountProvider(provider, linked.Contains(provider.Issuer)))];
    }

    public async Task<int> KeepUpAsync(CancellationToken ct)
    {
        var closed = await sessions.CloseExpiredAsync(ct);
        await groups.EnsureEveryoneInDefaultGroupAsync(DefaultGroupName, ct);
        await invitations.DeleteEndedAsync(clock.GetUtcNow().AddDays(-ExpiredInvitationKeptDays), ct);
        return closed;
    }

    public async Task<Account?> FindSignedInAsync(string? sessionToken, CancellationToken ct) =>
        string.IsNullOrEmpty(sessionToken) ? null : await sessions.FindAccountAsync(sessionToken, ct);

    public Task<Account?> SaveSettingsAsync(Guid accountId, InterfaceSettings settings, CancellationToken ct) =>
        users.SaveSettingsAsync(accountId, settings, ct);

    public Task<Account?> SetDisplayNameAsync(Guid accountId, string displayName, CancellationToken ct) =>
        users.SetDisplayNameAsync(accountId, displayName.Trim(), ct);

    public Task SetRegistrationOpenAsync(Account actor, bool open, CancellationToken ct) =>
        // The rule is here, whatever asks: a route today, something else tomorrow.
        actor.IsAdmin
            ? settings.SetFlagAsync(InstanceFlags.RegistrationOpen, open, ct)
            : throw new AccountException(AccountError.Forbidden);

    public async Task<NewInvitation> CreateInvitationAsync(Account actor, CancellationToken ct)
    {
        RequireAdministrator(actor);
        var now = clock.GetUtcNow();
        return await invitations.CreateAsync(actor.Id, now, now.AddDays(InvitationDays), ct);
    }

    public async Task<IReadOnlyList<Invitation>> GetInvitationsAsync(Account actor, CancellationToken ct)
    {
        RequireAdministrator(actor);
        return await invitations.PendingAsync(clock.GetUtcNow(), ct);
    }

    public async Task RevokeInvitationAsync(Account actor, Guid id, CancellationToken ct)
    {
        RequireAdministrator(actor);
        if (!await invitations.RevokeAsync(id, ct))
        {
            throw new AccountException(AccountError.InvitationUnknown);
        }
    }

    public async Task<DateTimeOffset> CheckInvitationAsync(string token, CancellationToken ct)
    {
        var check = await invitations.CheckAsync(token, clock.GetUtcNow(), ct);
        Refuse(check.State);
        return check.ExpiresAt!.Value;
    }

    public async Task LogoutAsync(string? sessionToken, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(sessionToken))
        {
            await sessions.CloseAsync(sessionToken, ct);
        }
    }

    public Task<int> SignOutElsewhereAsync(Account account, string sessionToken, CancellationToken ct) =>
        sessions.CloseOthersAsync(account.Id, sessionToken, ct);

    private async Task<Account> CreateFromProviderAsync(OidcProvider provider, ExternalIdentity identity, bool invited, CancellationToken ct)
    {
        // A provider that creates accounts lets in whomever its own policy lets in, registration closed or
        // not; an invitation lets in whom it was given to, used in the same transaction.
        if (!invited && !provider.CreatesAccounts && !await RegistrationAllowedAsync(ct))
        {
            throw new AccountException(AccountError.RegistrationClosed);
        }

        // An address the provider did not verify is not the account's: anyone could claim another's. Nor
        // is one that is not an address, whatever the provider says of it: the account goes without.
        var email = identity is { EmailVerified: true, Email: { } claimed }
            && NormaliseEmail(claimed) is { Length: <= EmailMaxLength } address
            && EmailShape().IsMatch(address)
                ? address
                : null;
        if (email is not null && await users.FindByEmailAsync(email, ct) is not null)
        {
            // Never attached by e-mail alone: the owner signs in first, then links the provider.
            throw new AccountException(AccountError.LinkProviderFirst);
        }

        // The other members read the name, and an address was given to the instance, not to them. Some
        // providers send it as the name, or as the user name, when they have no better one.
        var name = identity.DisplayName is { } sent && !EmailShape().IsMatch(sent)
            ? Cut(sent, Account.DisplayNameMaxLength)
            : "Player";
        return await CreateAccountAsync(email, name, password: null, ct);
    }

    /// <summary>Every account is created here, inside the caller's transaction: it is in the default
    /// group as soon as it exists, whether or not a sign-in follows.</summary>
    private async Task<Account> CreateAccountAsync(string? email, string displayName, HashedPassword? password, CancellationToken ct)
    {
        var account = await users.CreateAsync(email, displayName, password, await IsFirstAccountAsync(ct), ct);
        await groups.EnsureInDefaultGroupAsync(account.Id, DefaultGroupName, ct);
        return account;
    }

    /// <summary>Every sign-in ends here, the one of a new account included, inside its transaction.</summary>
    private async Task<SignedIn> OpenSessionAsync(Account account, CancellationToken ct)
    {
        // The account signing in is in the default group. The rule is restored here as well as when an
        // account is created: it may have been created by something that knows no groups (an instance
        // of the previous version during an update), and the group itself may be missing. This
        // account's membership only, which keeps the transaction short: every other account's is
        // restored on a schedule (KeepUpAsync), and at its own sign-in.
        await groups.EnsureInDefaultGroupAsync(account.Id, DefaultGroupName, ct);
        var token = await sessions.OpenAsync(account.Id, clock.GetUtcNow().AddDays(options.SessionDays), ct);
        return new SignedIn(account, token);
    }

    /// <summary>Refuses a registration with a password where there is none to make: sign-in with a
    /// password turned off, registration closed and no invitation, or the e-mail already an account's.</summary>
    private async Task RefuseRegistrationAsync(string address, bool invited, CancellationToken ct)
    {
        if (!await settings.GetFlagAsync(InstanceFlags.LocalSignIn, true, ct) || (!invited && !await RegistrationAllowedAsync(ct)))
        {
            throw new AccountException(AccountError.RegistrationClosed);
        }

        if (await users.FindByEmailAsync(address, ct) is not null)
        {
            throw new AccountException(AccountError.AccountExists);
        }
    }

    /// <summary>Refuses an invitation that lets nobody in, before anything is hashed or asked of an
    /// identity: asked again, for the last word, when it is used.</summary>
    private async Task RefuseInvitationAsync(string token, CancellationToken ct) =>
        Refuse((await invitations.CheckAsync(token, clock.GetUtcNow(), ct)).State);

    /// <summary>The account just created uses the invitation, inside its transaction. When the invitation
    /// is what lets it in (<paramref name="required"/>), one that lets nobody in refuses it, and the account
    /// is not created either; otherwise such an invitation is left as it is, and the account goes on.</summary>
    private async Task UseInvitationAsync(string token, Account account, bool required, CancellationToken ct)
    {
        var state = await invitations.ConsumeAsync(token, account.Id, clock.GetUtcNow(), ct);
        if (required)
        {
            Refuse(state);
        }
    }

    private static void Refuse(InvitationState state)
    {
        switch (state)
        {
            case InvitationState.Valid:
                return;
            case InvitationState.Used:
                throw new AccountException(AccountError.InvitationUsed);
            case InvitationState.Expired:
                throw new AccountException(AccountError.InvitationExpired);
            default:
                throw new AccountException(AccountError.InvitationUnknown);
        }
    }

    private static void RequireAdministrator(Account actor)
    {
        if (!actor.IsAdmin)
        {
            throw new AccountException(AccountError.Forbidden);
        }
    }

    /// <summary>The first account is always allowed and becomes the administrator; after it,
    /// registration is closed until an administrator opens it.</summary>
    private async Task<bool> RegistrationAllowedAsync(CancellationToken ct) =>
        await RegistrationAllowedAsync(await IsFirstAccountAsync(ct), ct);

    /// <summary>The first account can always be created; after it, only where the instance says so.</summary>
    private async Task<bool> RegistrationAllowedAsync(bool firstAccount, CancellationToken ct) =>
        firstAccount || await settings.GetFlagAsync(InstanceFlags.RegistrationOpen, false, ct);

    private async Task<bool> IsFirstAccountAsync(CancellationToken ct) => !await users.AnyAsync(ct);

    private static string NormaliseEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>A text cut to at most <paramref name="max"/> UTF-16 units, on a whole character: a
    /// character outside the first plane is two units, and keeping the first alone leaves a text that
    /// is no UTF-8, which PostgreSQL refuses.</summary>
    private static string Cut(string text, int max) =>
        text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EmailShape();
}
