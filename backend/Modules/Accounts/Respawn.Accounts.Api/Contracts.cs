using System.ComponentModel.DataAnnotations;
using Respawn.Accounts;

namespace Respawn.Accounts.Api;

// The bodies of the public API, version 1. Property names are written in snake_case on the wire.

/// <summary>An account.</summary>
/// <param name="Settings">The settings of the interface kept on the account; null while it never chose any,
/// and the browser's own choices apply.</param>
public sealed record UserResponse(Guid Id, string? Email, string DisplayName, bool IsAdmin, SettingsResponse? Settings)
{
    public static UserResponse From(Account account) => new(
        account.Id,
        account.Email,
        account.DisplayName,
        account.IsAdmin,
        account.Settings is { } settings
            ? new SettingsResponse(
                SettingWords.Of(settings.Language), SettingWords.Of(settings.Theme), SettingWords.Of(settings.Character))
            : null);
}

/// <summary>The settings of the interface.</summary>
/// <param name="Language">fr or en.</param>
/// <param name="Theme">system (the device's preference), dark or light.</param>
/// <param name="Character">pixel or plain: what the labels look like.</param>
public sealed record SettingsResponse(string Language, string Theme, string Character);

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

    [Required, StringLength(100)]
    public string DisplayName { get; init; } = "";

    [Required, StringLength(AccountOptions.PasswordMaxLength)]
    public string Password { get; init; } = "";
}

public sealed class LoginRequest
{
    [Required, StringLength(320)]
    public string Email { get; init; } = "";

    [Required, StringLength(AccountOptions.PasswordMaxLength)]
    public string Password { get; init; } = "";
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
public sealed record ShareResponse(string Scope, bool Shared, DateTimeOffset? Since);

/// <summary>The group shared with. <c>IsDefault</c>: the one every account of the instance belongs to.
/// <c>Members</c>: the other members' display names, in the order they joined; never their e-mail.</summary>
public sealed record ShareGroupResponse(string Name, bool IsDefault, IReadOnlyList<string> Members);

/// <summary><c>NewMember</c>: the display name of the latest member who joined since.</summary>
public sealed record AskToShareResponse(string NewMember);
