using Microsoft.AspNetCore.Identity;
using Respawn.Accounts;

namespace Respawn.Accounts.Infrastructure.Persistence;

/// <summary>An account. ASP.NET Core Identity owns the password hash, the failed-attempt count and the
/// lockout; the e-mail is lower-cased, and null for an account created from a provider that sends
/// none.</summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";

    public bool IsAdmin { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // The settings of the interface: the three together, or none (a check of the table says so).

    public Language? InterfaceLanguage { get; set; }

    public Theme? InterfaceTheme { get; set; }

    public Character? InterfaceCharacter { get; set; }

    /// <summary>When the account last answered "share your library?", or never.</summary>
    public DateTimeOffset? SharePromptAnsweredAt { get; set; }

    /// <summary>The account as the use cases see it.</summary>
    public Account ToAccount() => new(
        Id,
        Email,
        DisplayName,
        IsAdmin,
        InterfaceLanguage is { } language && InterfaceTheme is { } theme && InterfaceCharacter is { } character
            ? new InterfaceSettings(language, theme, character)
            : null,
        PasswordHash is not null);
}

/// <summary>A sharing scope. The default group holds every account; the database allows one only.</summary>
public sealed class UserGroup
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public Guid OwnerId { get; set; }

    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>An account in a group, once at most.</summary>
public sealed class GroupMembership
{
    public Guid GroupId { get; set; }

    public Guid UserId { get; set; }

    public DateTimeOffset JoinedAt { get; set; }
}

/// <summary>A scope of an account's, shared with a group since a moment. No row: private.</summary>
public sealed class Share
{
    public Guid OwnerId { get; set; }

    public Guid GroupId { get; set; }

    public ShareScope Scope { get; set; }

    public DateTimeOffset Since { get; set; }
}

/// <summary>An invitation: only the SHA-256 of its token is stored. Used once, by the account it created.</summary>
public sealed class InvitationRow
{
    public Guid Id { get; set; }

    public string TokenHash { get; set; } = "";

    /// <summary>The administrator who made it; null once their account is gone.</summary>
    public Guid? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public Guid? UsedBy { get; set; }
}

/// <summary>A signed-in browser. Only the SHA-256 of the cookie's token is stored.</summary>
public sealed class Session
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string TokenHash { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>A token of the public API. Only the SHA-256 of its secret is stored.</summary>
public sealed class ApiTokenRow
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Name { get; set; } = "";

    public string TokenHash { get; set; } = "";

    public string Hint { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }
}

/// <summary>An instance setting an administrator changes at run time.</summary>
public sealed class Setting
{
    public string Key { get; set; } = "";

    public string Value { get; set; } = "";
}
