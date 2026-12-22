namespace Respawn.Accounts;

/// <summary>A token of the public API, as its owner sees it: never its secret, which is shown once, when made.</summary>
/// <param name="Name">What its owner called it, to know it again.</param>
/// <param name="Hint">How it ends, to tell it from the others: <see cref="ApiTokenRules.Prefix"/>, an ellipsis, and
/// its last <see cref="ApiTokenRules.HintLength"/> characters.</param>
/// <param name="ExpiresAt">When it stops working; null for never.</param>
/// <param name="LastUsedAt">When it was last used, to the minute (<see cref="ApiTokenRules.UseRecordedEvery"/>); null
/// while never.</param>
public sealed record ApiToken(
    Guid Id, string Name, string Hint, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? LastUsedAt);

/// <summary>A token just made, with its secret: the only time it is told.</summary>
public sealed record NewApiToken(ApiToken Token, string Secret);

/// <summary>
/// The rules of the public API's tokens. A token reads, for its account and nothing more: the API answers it on
/// the routes that only read, and never as an administrator. Making, listing and revoking tokens needs a session,
/// and so does anything that writes. Its secret is random and kept only hashed, like a session's.
/// </summary>
public static class ApiTokenRules
{
    /// <summary>What every secret starts with, so a token is known for one where it is pasted or leaked.</summary>
    public const string Prefix = "rsp_";

    /// <summary>The characters of a secret a hint gives: few enough to say nothing of the rest.</summary>
    public const int HintLength = 4;

    public const int NameMaxLength = 100;

    /// <summary>The most tokens an account has at once, those expired and not yet deleted included.</summary>
    public const int MostPerAccount = 20;

    /// <summary>How long a token may be made to last, in days; or no end (null).</summary>
    public static readonly IReadOnlyList<int?> Lifetimes = [30, 90, 365, null];

    /// <summary>How often a token's last use is written: not at every request it reads.</summary>
    public static readonly TimeSpan UseRecordedEvery = TimeSpan.FromMinutes(1);

    /// <summary>Whether a text is written like a secret: what is not is never looked up.</summary>
    public static bool LooksLikeSecret(string? text) =>
        text is { Length: > 4 and <= 100 } && text.StartsWith(Prefix, StringComparison.Ordinal);

    public static string HintOf(string secret) => Prefix + "…" + secret[^HintLength..];
}
