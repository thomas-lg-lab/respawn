using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Respawn.Accounts.Infrastructure.Persistence;
using Sodium;
using Sodium.Exceptions;

namespace Respawn.Accounts.Infrastructure.Identity;

/// <summary>Argon2id through libsodium, plugged into ASP.NET Core Identity in place of its PBKDF2
/// default. libsodium picks the salt, encodes the parameters in the hash and compares in constant
/// time: nothing of that is written here.</summary>
internal sealed class Argon2PasswordHasher : IPasswordHasher<AppUser>
{
    private const PasswordHash.StrengthArgon Strength = PasswordHash.StrengthArgon.Interactive;

    private static readonly Lazy<string> Dummy = new(() => Hash(Tokens.New().Token));

    /// <summary>A hash of a password nobody knows. Verified against when the account does not exist or
    /// has no password, so a wrong e-mail costs as much time as a wrong password.</summary>
    public static string DummyHash => Dummy.Value;

    public string HashPassword(AppUser user, string password) => Hash(password);

    public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
    {
        if (!PasswordHash.ArgonHashStringVerify(hashedPassword, providedPassword))
        {
            return PasswordVerificationResult.Failed;
        }

        return OfAnotherKind(hashedPassword)
            ? PasswordVerificationResult.SuccessRehashNeeded
            : PasswordVerificationResult.Success;
    }

    /// <summary>Whether a hash kept is of another kind than today's, which the right password replaces:
    /// read from the hash alone, so that replacing it can be paid for whatever the password. A hash that
    /// is no Argon2id one (Identity's own) is never verified, so never replaced.</summary>
    public static bool OfAnotherKind(string hashedPassword)
    {
        try
        {
            return PasswordHash.ArgonPasswordNeedsRehash(hashedPassword, Strength);
        }
        catch (InvalidPasswordStringException)
        {
            return false;
        }
    }

    // libsodium returns a fixed-size buffer: the padding after the hash is not part of it.
    private static string Hash(string password) => PasswordHash.ArgonHashString(password, Strength).TrimEnd('\0');
}

/// <summary>The turns to hash as the directory asks for them, which a test wraps to know when one is
/// asked for.</summary>
internal interface IPasswordTurns
{
    Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct);
}

/// <summary>How many passwords are hashed or verified at once in the app, one for its process.
/// Argon2id takes tens of megabytes for each, on purpose: with no bound, a handful of sign-ins sent
/// together would ask for more memory than the app is given, and the app would be stopped. The others
/// wait their turn, and the directory waits it outside any transaction: what waits holds no connection.</summary>
internal sealed class PasswordTurns : IPasswordTurns
{
    public const int AtOnce = 2;

    // Never disposed, on purpose: it holds nothing to free while no wait handle is asked of it, and
    // a sign-in that hashes while the app stops must still be able to give its turn back.
    private readonly SemaphoreSlim _turns = new(AtOnce, AtOnce);

    public async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await _turns.WaitAsync(ct);
        try
        {
            return await work();
        }
        finally
        {
            _turns.Release();
        }
    }
}

/// <summary>Opaque tokens: random bytes for the browser, their SHA-256 for the database.</summary>
internal static class Tokens
{
    public static string Digest(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>A random token, and the digest that is stored.</summary>
    public static (string Token, string Hash) New()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (token, Digest(token));
    }
}
