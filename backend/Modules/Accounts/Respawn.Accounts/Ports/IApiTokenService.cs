namespace Respawn.Accounts.Ports;

/// <summary>The public API's tokens of an account (<see cref="ApiTokenRules"/>).</summary>
public interface IApiTokenService
{
    /// <summary>Makes a token for <paramref name="account"/>, which lasts <paramref name="lifetimeDays"/> (one of
    /// <see cref="ApiTokenRules.Lifetimes"/>, null for no end), and tells its secret, this once.</summary>
    /// <exception cref="ArgumentException">A name with nothing to see or longer than
    /// <see cref="ApiTokenRules.NameMaxLength"/>, or a lifetime not offered.</exception>
    /// <exception cref="AccountException"><see cref="AccountError.TooManyTokens"/>: the account has
    /// <see cref="ApiTokenRules.MostPerAccount"/> already.</exception>
    Task<NewApiToken> CreateAsync(Account account, string name, int? lifetimeDays, CancellationToken ct);

    /// <summary>The account's tokens that still work, the last made first.</summary>
    Task<IReadOnlyList<ApiToken>> ListAsync(Account account, CancellationToken ct);

    /// <summary>Revokes a token of the account: it stops working at once.</summary>
    /// <exception cref="AccountException"><see cref="AccountError.UnknownToken"/>: the account has no such token.</exception>
    Task RevokeAsync(Account account, Guid tokenId, CancellationToken ct);

    /// <summary>The account a secret reads for, while its token works; null otherwise. Writes when the token was
    /// last used, at most every <see cref="ApiTokenRules.UseRecordedEvery"/>.</summary>
    Task<Account?> FindReaderAsync(string? secret, CancellationToken ct);

    /// <summary>Deletes the tokens that expired, and says how many: an expired token reads for nobody, deleted or
    /// not.</summary>
    Task<int> DeleteExpiredAsync(CancellationToken ct);
}
