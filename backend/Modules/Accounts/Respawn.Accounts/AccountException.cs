namespace Respawn.Accounts;

/// <summary>Why an account request was refused. The API turns each one into its status and code.</summary>
public enum AccountError
{
    InvalidEmail,
    WeakPassword,
    RegistrationClosed,
    AccountExists,

    /// <summary>The provider's e-mail belongs to an account: its owner signs in first, then links.</summary>
    LinkProviderFirst,
    LocalSignInDisabled,
    InvalidCredentials,

    /// <summary>The account signs in through a provider only: it has no password to change.</summary>
    NoPassword,

    /// <summary>The identity a provider proved is already linked to another account of the instance.</summary>
    ProviderLinkedElsewhere,

    /// <summary>Only an administrator of the instance may do that.</summary>
    Forbidden,

    /// <summary>No invitation has this token (or this id): never made, or taken back.</summary>
    InvitationUnknown,

    /// <summary>The invitation already let someone in.</summary>
    InvitationUsed,

    /// <summary>The invitation's time is over.</summary>
    InvitationExpired,

    /// <summary>The account has no API token of this id: never made, revoked, or expired and deleted.</summary>
    UnknownToken,

    /// <summary>The account has as many API tokens as it may (<see cref="ApiTokenRules.MostPerAccount"/>).</summary>
    TooManyTokens,
}

public sealed class AccountException(AccountError error) : Exception(error.ToString())
{
    public AccountError Error { get; } = error;
}
