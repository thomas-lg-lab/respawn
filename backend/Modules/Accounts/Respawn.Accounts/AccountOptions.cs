namespace Respawn.Accounts;

/// <summary>The account rules an operator sets when the app starts.</summary>
public sealed class AccountOptions
{
    public int SessionDays { get; init; } = 30;

    /// <summary>The shortest local password, from 1 to <see cref="PasswordMaxLength"/>.</summary>
    public int PasswordMinLength { get; init; } = 12;

    /// <summary>The longest password a request may carry: past it, hashing it is only work for the server.</summary>
    public const int PasswordMaxLength = 256;

    /// <summary>Failed sign-ins before an account is locked.</summary>
    public int LockoutThreshold { get; init; } = 5;

    public int LockoutMinutes { get; init; } = 15;

    /// <summary>Whether an account signs in and registers with an e-mail and a password. Off, a sign-in
    /// provider is the only way in, and the start is refused without one.</summary>
    public bool LocalSignIn { get; init; } = true;

    public IReadOnlyList<OidcProvider> OidcProviders { get; init; } = [];
}

/// <summary>Instance settings kept in the database, by their stored key: read at each request, so a
/// change needs no restart. An administrator opens and closes registration.</summary>
public static class InstanceFlags
{
    public const string RegistrationOpen = "registration_open";
}
