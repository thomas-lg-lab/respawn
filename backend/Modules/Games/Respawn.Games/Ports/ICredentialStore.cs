namespace Respawn.Games.Ports;

/// <summary>The access owners give to read their own store accounts with (a Steam Web API key), one per
/// linked account. Kept encrypted, and gone with the linked account. What it holds is handed back only
/// to the sync: never to a caller of the API, and never written in a log.</summary>
public interface ICredentialStore
{
    /// <summary>Gives a linked account its owner's access, in place of the one it had. False when there
    /// is no such linked account.</summary>
    /// <exception cref="CredentialException">The instance cannot keep it.</exception>
    Task<bool> SetAsync(Guid linkedAccountId, string credential, DateTimeOffset at, CancellationToken ct);

    /// <summary>Takes a linked account's own access away: it is read with the instance's again. False
    /// when there is no such linked account; true when it had none.</summary>
    Task<bool> RemoveAsync(Guid linkedAccountId, CancellationToken ct);

    /// <summary>The access the owner gave on a linked account; null when they gave none.</summary>
    /// <exception cref="CredentialException">One was given, and cannot be read back.</exception>
    Task<string?> FindAsync(Guid linkedAccountId, CancellationToken ct);

    /// <summary>While the instance's encryption key is changed: every access the previous key sealed is
    /// sealed again with the current one. Null when no previous key is given.</summary>
    /// <exception cref="CredentialException">The instance has no usable encryption key, or what it was
    /// given as the previous one is not a key.</exception>
    Task<CredentialsResealed?> ResealAsync(CancellationToken ct);
}

/// <summary>What a pass over the accesses given did while the encryption key is changed.</summary>
/// <param name="Resealed">How many were sealed again with the current key.</param>
/// <param name="Unreadable">How many neither key opens: their owners have to give them again.</param>
public sealed record CredentialsResealed(int Resealed, int Unreadable);
