using Respawn.SharedKernel;

namespace Respawn.Accounts.Api;

/// <summary>Every refusal the Accounts module answers, declared once (the README's table of codes is checked
/// against them).</summary>
internal static class AccountErrors
{
    public static readonly ApiError NotSignedIn = new(401, "not_signed_in", "Sign in to continue.");
    public static readonly ApiError InvalidCredentials = new(401, "invalid_credentials", "Wrong e-mail or password, or the account is locked for a while.");
    public static readonly ApiError Forbidden = new(403, "forbidden", "This account may not do that.");
    public static readonly ApiError RegistrationClosed = new(403, "registration_closed", "Registration is closed on this instance.");
    public static readonly ApiError LocalSignInDisabled = new(403, "local_sign_in_disabled", "Local sign-in is disabled on this instance.");
    public static readonly ApiError AccountExists = new(409, "account_exists", "An account already uses this e-mail address.");
    public static readonly ApiError InvitationUnknown = new(404, "invitation_unknown", "This invitation does not exist, or was taken back.");
    public static readonly ApiError NoPassword = new(409, "no_password", "This account has no password: it signs in through a provider.");
    public static readonly ApiError InvitationUsed = new(409, "invitation_used", "This invitation has already been used.");
    public static readonly ApiError InvitationExpired = new(410, "invitation_expired", "This invitation has expired.");
    public static readonly ApiError UnknownScope = new(404, "unknown_scope", "There is no such thing to share: library, opinions or activity.");
    public static readonly ApiError InvalidEmail = new(422, "invalid_email", "Enter a valid e-mail address.");
    public static readonly ApiError ReadOnlyToken = new(403, "read_only_token", "An API token only reads: this needs a session.");
    public static readonly ApiError UnknownToken = new(404, "unknown_token", "There is no such API token, or it was revoked.");
    public static readonly ApiError TooManyTokens = new(409, "too_many_tokens", "This account has as many API tokens as it may: revoke one first.");

    /// <summary>Never sent as declared: always said with the length the instance asks for
    /// (<see cref="AccountsApi.Refusal"/>).</summary>
    public static readonly ApiError WeakPassword = new(422, "weak_password", "The password needs at least N characters.");
}
