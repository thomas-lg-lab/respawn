namespace Respawn.Games.Infrastructure.Credentials;

/// <summary>Where the instance's encryption key comes from: the environment, or a file that may appear,
/// and change, after the app has started. It seals what owners give to read their own store accounts
/// with; without it, nobody can give one, and the instance's own access is the only one.
///
/// A previous key may be given beside it while the key is changed: what was sealed with the previous one
/// still opens, and is sealed again with the current one as it is read.</summary>
public sealed class EncryptionOptions
{
    /// <summary>The length of the key: 32 bytes, written in base64.</summary>
    public const int KeyBytes = 32;

    /// <summary>The fewest different bytes a key may hold. 32 random bytes hold about 30 different
    /// values, and fewer than 16 practically never happens; a placeholder (all zeros, one repeated
    /// letter, a short pattern) holds a handful. A placeholder is a key anyone can guess.</summary>
    private const int MinDistinctBytes = 16;

    public string? Key { get; init; }

    public string KeyFile { get; init; } = "/secrets/encryption-key";

    /// <summary>The key the current one replaces, only while what it sealed is sealed again.</summary>
    public string? PreviousKey { get; init; }

    public string PreviousKeyFile { get; init; } = "/secrets/encryption-key-previous";

    /// <summary>The key, as it is now: read again on each call, nothing is cached.</summary>
    /// <exception cref="CredentialException">No key was given, what was given is not 32 bytes in
    /// base64, or it is a placeholder rather than random bytes. The message never quotes it.</exception>
    public byte[] Resolve() =>
        Parse(SecretText.Read(Key, KeyFile) ?? throw new CredentialException("the instance has no encryption key"), "encryption key");

    /// <summary>The previous key, as it is now; null when none is given.</summary>
    /// <exception cref="CredentialException">What was given is not a key, as for <see cref="Resolve"/>.</exception>
    public byte[]? ResolvePrevious() =>
        SecretText.Read(PreviousKey, PreviousKeyFile) is { } text ? Parse(text, "previous encryption key") : null;

    private static byte[] Parse(string text, string what)
    {
        var key = new byte[KeyBytes];
        if (!Convert.TryFromBase64String(text, key, out var written) || written != KeyBytes)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            throw new CredentialException($"what the instance was given as its {what} is not {KeyBytes} bytes in base64");
        }

        if (key.Distinct().Count() < MinDistinctBytes)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            throw new CredentialException($"what the instance was given as its {what} is not random: make one with openssl rand -base64 32");
        }

        return key;
    }
}
