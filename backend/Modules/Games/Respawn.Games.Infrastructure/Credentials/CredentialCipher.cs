using System.Security.Cryptography;
using System.Text;
using Sodium;

namespace Respawn.Games.Infrastructure.Credentials;

/// <summary>
/// Seals an owner's access to a store before it is stored, and opens it for the sync: libsodium's
/// XChaCha20-Poly1305 (an authenticated encryption, through Sodium.Core) under the instance's key, with
/// a new random nonce each time. The linked account's id is bound to it as associated data: a sealed
/// value copied onto another account does not open there.
///
/// What is stored: a version byte, the nonce, then the sealed text. The version leaves room for another
/// construction later; there is one today. The key may change: a previous one is still tried (see
/// <see cref="Open"/>).
/// </summary>
internal sealed class CredentialCipher(Func<EncryptionOptions> options)
{
    private const byte Version = 1;

    private const int NonceBytes = 24;

    private const string NotThisKey = "the instance's encryption key is not the one it was kept with";

    private static readonly byte[] Purpose = "respawn:games:linked-account-credential:v1:"u8.ToArray();

    /// <exception cref="CredentialException">The instance has no usable encryption key.</exception>
    public byte[] Seal(Guid linkedAccountId, string credential)
    {
        var key = options().Resolve();
        try
        {
            return Seal(linkedAccountId, credential, key);
        }
        finally
        {
            // The instance's key is not left in a buffer of ours.
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Opens what was sealed for an account: with the instance's key, or with the previous one
    /// while one is given (<see cref="EncryptionOptions.ResolvePrevious"/>). Opened with the previous
    /// one, it is sealed again at once with the very key bytes that were just tried: a key changed
    /// between the two is never mixed in.</summary>
    /// <exception cref="CredentialException">The instance has no usable encryption key, neither key is the
    /// one it was sealed with (the message says it too when the previous key given is not one), or what
    /// is stored was not sealed for this account.</exception>
    public Opened Open(Guid linkedAccountId, byte[] kept)
    {
        if (kept.Length <= 1 + NonceBytes || kept[0] != Version)
        {
            throw new CredentialException("it was not kept in a form this version of the app reads");
        }

        var settings = options();
        var key = settings.Resolve();
        try
        {
            if (TryOpen(linkedAccountId, kept, key) is { } clear)
            {
                return new Opened(clear, null);
            }

            byte[]? previous;
            try
            {
                previous = settings.ResolvePrevious();
            }
            catch (CredentialException ex)
            {
                throw new CredentialException($"{NotThisKey}, and {ex.Message}", ex);
            }

            if (previous is null)
            {
                throw new CredentialException(NotThisKey);
            }

            try
            {
                return TryOpen(linkedAccountId, kept, previous) is { } underPrevious
                    ? new Opened(underPrevious, Seal(linkedAccountId, underPrevious, key))
                    : throw new CredentialException(NotThisKey);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(previous);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Whether a previous key is given; if so, both keys are usable. Nothing else is checked when
    /// none is given: an instance with no encryption key at all is not in trouble.</summary>
    /// <exception cref="CredentialException">A previous key is given, and the instance has no usable
    /// encryption key, or what was given as the previous one is not a key.</exception>
    public bool HasPrevious()
    {
        var settings = options();
        if (settings.ResolvePrevious() is not { } previous)
        {
            return false;
        }

        CryptographicOperations.ZeroMemory(previous);
        CryptographicOperations.ZeroMemory(settings.Resolve());
        return true;
    }

    private static byte[] Seal(Guid linkedAccountId, string credential, byte[] key)
    {
        var clear = Encoding.UTF8.GetBytes(credential);
        try
        {
            var nonce = SecretAeadXChaCha20Poly1305.GenerateNonce();
            var text = SecretAeadXChaCha20Poly1305.Encrypt(clear, nonce, key, Bound(linkedAccountId));
            return [Version, .. nonce, .. text];
        }
        finally
        {
            // The owner's key is not left in a buffer of ours either.
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    /// <summary>The clear text, or null when the key does not open it.</summary>
    private static string? TryOpen(Guid linkedAccountId, byte[] kept, byte[] key)
    {
        byte[]? clear = null;
        try
        {
            clear = SecretAeadXChaCha20Poly1305.Decrypt(kept[(1 + NonceBytes)..], kept[1..(1 + NonceBytes)], key, Bound(linkedAccountId));
            // The string handed to the sync is the one copy left: a string cannot be wiped.
            return Encoding.UTF8.GetString(clear);
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            if (clear is not null)
            {
                CryptographicOperations.ZeroMemory(clear);
            }
        }
    }

    private static byte[] Bound(Guid linkedAccountId) => [.. Purpose, .. linkedAccountId.ToByteArray(bigEndian: true)];
}

/// <summary>What was opened: the clear text, and when the previous key opened it, the same sealed again
/// with the current key, to be kept in its place.</summary>
internal sealed record Opened(string Credential, byte[]? SealedAgain);
