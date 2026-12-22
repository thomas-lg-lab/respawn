using System.ComponentModel.DataAnnotations;
using Respawn.Accounts;

namespace Respawn.Accounts.Api;

// The bodies of the public API, version 1. Property names are written in snake_case on the wire.

/// <summary>An account.</summary>
/// <param name="Settings">The settings of the interface kept on the account; null while it never chose any,
/// and the browser's own choices apply.</param>
/// <param name="HasPassword">Whether the account signs in with a local password, which it may then change; false
/// for an account that signs in through a provider only.</param>
public sealed record UserResponse(Guid Id, string? Email, string DisplayName, bool IsAdmin, SettingsResponse? Settings, bool HasPassword)
{
    public static UserResponse From(Account account) => new(
        account.Id,
        account.Email,
        account.DisplayName,
        account.IsAdmin,
        account.Settings is { } settings
            ? new SettingsResponse(
                SettingWords.Of(settings.Language), SettingWords.Of(settings.Theme), SettingWords.Of(settings.Character))
            : null,
        account.HasPassword);
}

/// <summary>The settings of the interface.</summary>
/// <param name="Language">fr or en.</param>
/// <param name="Theme">system (the device's preference), dark or light.</param>
/// <param name="Character">pixel or plain: what the labels look like.</param>
public sealed record SettingsResponse(
    [property: AllowedValues(SettingWords.French, SettingWords.English)] string Language,
    [property: AllowedValues(SettingWords.System, SettingWords.Dark, SettingWords.Light)] string Theme,
    [property: AllowedValues(SettingWords.Pixel, SettingWords.Plain)] string Character);

/// <summary>Whether anyone may register.</summary>
public sealed class RegistrationRequest
{
    [Required]
    public bool? Open { get; init; }
}

/// <summary>The settings of the interface, the three together: they replace the ones the account had.</summary>
public sealed class SettingsRequest
{
    /// <summary>fr or en.</summary>
    [Required, AllowedValues(SettingWords.French, SettingWords.English)]
    public string Language { get; init; } = "";

    /// <summary>system (the device's preference), dark or light.</summary>
    [Required, AllowedValues(SettingWords.System, SettingWords.Dark, SettingWords.Light)]
    public string Theme { get; init; } = "";

    /// <summary>pixel or plain: what the labels look like.</summary>
    [Required, AllowedValues(SettingWords.Pixel, SettingWords.Plain)]
    public string Character { get; init; } = "";

    /// <summary>The settings, once the request is valid.</summary>
    public InterfaceSettings ToSettings() => new(
        SettingWords.ToLanguage(Language), SettingWords.ToTheme(Theme), SettingWords.ToCharacter(Character));
}

/// <summary>A provider the sign-in page may offer: <c>Name</c> goes in the address that starts a sign-in
/// through it (<c>/api/v1/auth/oidc/{name}</c>), <c>Label</c> is what the page shows.</summary>
public sealed record ProviderResponse(string Name, string Label);

/// <summary>A provider of the instance as the signed-in account sees it: <c>Linked</c> when the account
/// already signs in with it, otherwise it may be linked (<c>/api/v1/auth/oidc/{name}/link</c>).</summary>
public sealed record AccountProviderResponse(string Name, string Label, bool Linked);

/// <summary>What "sign out everywhere else" did: how many sessions of the account it closed, this one apart.</summary>
public sealed record SessionsClosedResponse(int Closed);

/// <param name="Id">What revokes it.</param>
/// <param name="Name">What its owner called it.</param>
/// <param name="Hint">How it ends (<c>rsp_…k3Xz</c>), to tell it from the others; never the secret.</param>
/// <param name="CreatedAt">When it was made.</param>
/// <param name="ExpiresAt">When it stops working; null for never.</param>
/// <param name="LastUsedAt">When it was last used, to the minute; null while never.</param>
public sealed record ApiTokenResponse(
    Guid Id, string Name, string Hint, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? LastUsedAt)
{
    public static ApiTokenResponse From(ApiToken token) =>
        new(token.Id, token.Name, token.Hint, token.CreatedAt, token.ExpiresAt, token.LastUsedAt);
}

/// <param name="Tokens">The account's tokens that still work, the last made first.</param>
public sealed record ApiTokensResponse(IReadOnlyList<ApiTokenResponse> Tokens);

/// <param name="Token">The token, as the list gives it.</param>
/// <param name="Secret">What a client sends in <c>Authorization: Bearer</c>. Told this once: the instance keeps
/// only its hash.</param>
public sealed record NewApiTokenResponse(ApiTokenResponse Token, string Secret);

/// <summary>A token of the public API to make.</summary>
public sealed class ApiTokenRequest : IValidatableObject
{
    /// <summary>What to call it, to know it again: kept without the spaces around it.</summary>
    [Required, AccountName]
    public string Name { get; init; } = "";

    /// <summary>How long it lasts, in days: 30, 90 or 365; null, or absent, for no end.</summary>
    public int? ExpiresInDays { get; init; }

    // Not [AllowedValues]: the API's description would keep its null alone, and say no number is allowed.
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!ApiTokenRules.Lifetimes.Contains(ExpiresInDays))
        {
            yield return new ValidationResult("A token lasts 30, 90 or 365 days, or has no end.", [nameof(ExpiresInDays)]);
        }
    }
}

/// <summary>What the sign-in page may offer. <c>FirstAccount</c>: no account exists yet, so the one created
/// now becomes the administrator. <c>PasswordMinLength</c>: the one rule a new local password must meet.</summary>
public sealed record ConfigResponse(
    bool LocalSignIn,
    bool RegistrationOpen,
    bool FirstAccount,
    int PasswordMinLength,
    IReadOnlyList<ProviderResponse> OidcProviders);

public sealed class RegisterRequest
{
    [Required, StringLength(320)]
    public string Email { get; init; } = "";

    [Required, AccountName]
    public string DisplayName { get; init; } = "";

    [Required, StringLength(AccountOptions.PasswordMaxLength)]
    public string Password { get; init; } = "";

    /// <summary>The token of an invitation: the account is created while registration is closed too, and
    /// the invitation is used by it.</summary>
    [StringLength(InvitationRequest.TokenMaxLength, MinimumLength = 1)]
    public string? Invitation { get; init; }
}

/// <summary>The token of an invitation, as the link the administrator passed on carries it.</summary>
public sealed class InvitationRequest
{
    /// <summary>Far more than a token is long (43 characters): a text longer is no token.</summary>
    public const int TokenMaxLength = 100;

    [Required, StringLength(TokenMaxLength, MinimumLength = 1)]
    public string Token { get; init; } = "";
}

/// <summary>An invitation still to be used.</summary>
public sealed record InvitationResponse(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt)
{
    public static InvitationResponse From(Invitation invitation) => new(invitation.Id, invitation.CreatedAt, invitation.ExpiresAt);
}

/// <summary>An invitation just made. <c>Token</c> is told this once and never again: the front builds the
/// link from it.</summary>
public sealed record NewInvitationResponse(Guid Id, string Token, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

/// <summary>A valid invitation: until when it lets someone in.</summary>
public sealed record InvitationCheckResponse(DateTimeOffset ExpiresAt);

public sealed class LoginRequest
{
    [Required, StringLength(320)]
    public string Email { get; init; } = "";

    [Required, StringLength(AccountOptions.PasswordMaxLength)]
    public string Password { get; init; } = "";
}

/// <summary>A new password for the signed-in account, and the one it has, which proves who asks.</summary>
public sealed class PasswordRequest
{
    [Required, StringLength(AccountOptions.PasswordMaxLength)]
    public string CurrentPassword { get; init; } = "";

    [Required, StringLength(AccountOptions.PasswordMaxLength)]
    public string NewPassword { get; init; } = "";
}

/// <summary>The name the other members of the instance see the signed-in account by.</summary>
public sealed class DisplayNameRequest
{
    /// <summary>Kept without the spaces around it. Another account may have the same.</summary>
    [Required, AccountName]
    public string DisplayName { get; init; } = "";
}

/// <summary>A display name <see cref="DisplayNameRule"/> allows, at registration and when it changes. The
/// length is also the attribute's own, which is how the API's description says it.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class AccountNameAttribute() : StringLengthAttribute(DisplayNameRule.MaxLength)
{
    public override bool IsValid(object? value) =>
        base.IsValid(value) && (value is not string name || DisplayNameRule.Allows(name.Trim()));
}

/// <summary>What the signed-in account shares and with whom.</summary>
/// <param name="Scopes">library, opinions and activity, always the three, in this order.</param>
/// <param name="Group">The group they are shared with.</param>
/// <param name="AskToShare">Set while the account shares no library and someone joined its group since it
/// joined or last answered "not now": the front asks once whether to share the library. Null otherwise.</param>
public sealed record SharesResponse(IReadOnlyList<ShareResponse> Scopes, ShareGroupResponse Group, AskToShareResponse? AskToShare)
{
    public static SharesResponse From(Sharing sharing) => new(
        [.. sharing.Scopes.Select(each => new ShareResponse(ShareWords.Of(each.Scope), each.Since is not null, each.Since))],
        new ShareGroupResponse(
            sharing.Group.Name, sharing.Group.IsDefault, [.. sharing.Group.OthersByJoining.Select(member => member.DisplayName)]),
        sharing.AskFor is { } member ? new AskToShareResponse(member.DisplayName) : null);
}

/// <summary>One scope: <c>Shared</c> with the group since <c>Since</c>, or private (<c>Since</c> null).</summary>
public sealed record ShareResponse(
    [property: AllowedValues(ShareWords.Library, ShareWords.Opinions, ShareWords.Activity)] string Scope, bool Shared, DateTimeOffset? Since);

/// <summary>The group shared with. <c>IsDefault</c>: the one every account of the instance belongs to.
/// <c>Members</c>: the other members' display names, in the order they joined; never their e-mail.</summary>
public sealed record ShareGroupResponse(string Name, bool IsDefault, IReadOnlyList<string> Members);

/// <summary><c>NewMember</c>: the display name of the latest member who joined since.</summary>
public sealed record AskToShareResponse(string NewMember);
