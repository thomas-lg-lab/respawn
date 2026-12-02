using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Respawn.Accounts.Infrastructure.Persistence;
using Respawn.Accounts.Ports;
using Sodium;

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

        return PasswordHash.ArgonPasswordNeedsRehash(hashedPassword, Strength)
            ? PasswordVerificationResult.SuccessRehashNeeded
            : PasswordVerificationResult.Success;
    }

    // libsodium returns a fixed-size buffer: the padding after the hash is not part of it.
    private static string Hash(string password) => PasswordHash.ArgonHashString(password, Strength).TrimEnd('\0');
}

/// <summary>How many passwords are hashed or verified at once in this process. Argon2id takes tens of
/// megabytes for each, on purpose: with no bound, a handful of sign-ins sent together would ask for more
/// memory than the app is given, and the app would be stopped. The others wait their turn, and they
/// wait it before their transaction (<see cref="IPasswordTurns"/>): the directory, which hashes inside
/// one, takes no turn itself and refuses to hash without.</summary>
internal static class PasswordWork
{
    public const int AtOnce = 2;

    private static readonly SemaphoreSlim Turns = new(AtOnce, AtOnce);

    /// <summary>Whether what runs now runs inside a turn: true for the work of <see cref="RunAsync"/>
    /// and what it awaits, and for nothing else.</summary>
    private static readonly AsyncLocal<bool> InTurn = new();

    public static async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await Turns.WaitAsync(ct);
        try
        {
            InTurn.Value = true;
            return await work();
        }
        finally
        {
            Turns.Release();
        }
    }

    /// <summary>Refuses to hash outside a turn: a caller that took none would hash with no bound, and
    /// one that took it late would wait for it with its transaction open.</summary>
    public static void RequireTurn()
    {
        if (!InTurn.Value)
        {
            throw new InvalidOperationException("a password is hashed inside a turn of IPasswordTurns, taken before the transaction");
        }
    }
}

internal sealed class PasswordTurns : IPasswordTurns
{
    public Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct) => PasswordWork.RunAsync(work, ct);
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
