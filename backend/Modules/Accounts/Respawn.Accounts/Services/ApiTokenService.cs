using Respawn.Accounts.Ports;

namespace Respawn.Accounts.Services;

public sealed class ApiTokenService(IApiTokenStore tokens, TimeProvider clock) : IApiTokenService
{
    public async Task<NewApiToken> CreateAsync(Account account, string name, int? lifetimeDays, CancellationToken ct)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0 || trimmed.Length > ApiTokenRules.NameMaxLength)
        {
            throw new ArgumentException("A token's name has something to see, and is not too long.", nameof(name));
        }

        if (!ApiTokenRules.Lifetimes.Contains(lifetimeDays))
        {
            throw new ArgumentException("A token lasts one of the lifetimes offered.", nameof(lifetimeDays));
        }

        var now = clock.GetUtcNow();
        if (await tokens.CountAsync(account.Id, ct) >= ApiTokenRules.MostPerAccount)
        {
            throw new AccountException(AccountError.TooManyTokens);
        }

        return await tokens.CreateAsync(account.Id, trimmed, now, lifetimeDays is { } days ? now.AddDays(days) : null, ct);
    }

    public Task<IReadOnlyList<ApiToken>> ListAsync(Account account, CancellationToken ct) =>
        tokens.ListAsync(account.Id, clock.GetUtcNow(), ct);

    public async Task RevokeAsync(Account account, Guid tokenId, CancellationToken ct)
    {
        if (!await tokens.DeleteAsync(account.Id, tokenId, ct))
        {
            throw new AccountException(AccountError.UnknownToken);
        }
    }

    public async Task<Account?> FindReaderAsync(string? secret, CancellationToken ct) =>
        ApiTokenRules.LooksLikeSecret(secret) ? await tokens.FindAccountAsync(secret!, clock.GetUtcNow(), ct) : null;

    public Task<int> DeleteExpiredAsync(CancellationToken ct) => tokens.DeleteExpiredAsync(clock.GetUtcNow(), ct);
}
