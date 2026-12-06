using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Respawn.Games.Infrastructure.Persistence;
using Respawn.Games.Ports;

namespace Respawn.Games.Infrastructure.Credentials;

/// <summary>An owner's own access to a store, sealed on its linked account's row: unlinking the account
/// deletes it with the row.</summary>
internal sealed class EfCredentialStore(GamesDbContext db, CredentialCipher cipher, ResealTrouble trouble) : ICredentialStore
{
    public async Task<bool> SetAsync(Guid linkedAccountId, string credential, DateTimeOffset at, CancellationToken ct)
    {
        var kept = cipher.Seal(linkedAccountId, credential);
        return await db.LinkedAccounts
            .Where(a => a.Id == linkedAccountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Credential, kept).SetProperty(a => a.CredentialSetAt, at), ct) == 1;
    }

    public async Task<bool> RemoveAsync(Guid linkedAccountId, CancellationToken ct) =>
        await db.LinkedAccounts
            .Where(a => a.Id == linkedAccountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Credential, (byte[]?)null).SetProperty(a => a.CredentialSetAt, (DateTimeOffset?)null), ct) == 1;

    /// <summary>The owner's access, opened. Opened with the previous encryption key, it is sealed again
    /// with the current one and kept, unless it changed meanwhile. That keeping is on the way only: when
    /// it fails, the access is handed back all the same, the trouble is said once, and the next read or
    /// <see cref="ResealAsync(CancellationToken)"/> tries again.</summary>
    public async Task<string?> FindAsync(Guid linkedAccountId, CancellationToken ct)
    {
        var kept = await db.LinkedAccounts.AsNoTracking()
            .Where(a => a.Id == linkedAccountId)
            .Select(a => a.Credential)
            .FirstOrDefaultAsync(ct);
        if (kept is null)
        {
            return null;
        }

        var opened = cipher.Open(linkedAccountId, kept);
        if (opened.SealedAgain is { } sealedAgain)
        {
#pragma warning disable CA1031 // whatever keeping it again throws, the access was read and is handed back
            try
            {
                await KeepSealedAgainAsync(linkedAccountId, kept, sealedAgain, ct);
                trouble.Over();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                trouble.Said(ex);
            }
#pragma warning restore CA1031
        }

        return opened.Credential;
    }

    public async Task<CredentialsResealed?> ResealAsync(CancellationToken ct)
    {
        if (!cipher.HasPrevious())
        {
            return null;
        }

        var rows = await db.LinkedAccounts.AsNoTracking()
            .Where(a => a.Credential != null)
            .Select(a => new { a.Id, a.Credential })
            .ToListAsync(ct);
        var (resealed, unreadable) = (0, 0);
        foreach (var row in rows)
        {
            Opened opened;
            try
            {
                opened = cipher.Open(row.Id, row.Credential!);
            }
            catch (CredentialException)
            {
                unreadable++;
                continue;
            }

            if (opened.SealedAgain is { } sealedAgain && await KeepSealedAgainAsync(row.Id, row.Credential!, sealedAgain, ct))
            {
                resealed++;
            }
        }

        return new CredentialsResealed(resealed, unreadable);
    }

    /// <summary>Keeps what was sealed again in place of what was read, only if that is still what the row
    /// holds: an access given meanwhile is never overwritten with the one it replaced. True when kept.</summary>
    internal async Task<bool> KeepSealedAgainAsync(Guid linkedAccountId, byte[] kept, byte[] sealedAgain, CancellationToken ct) =>
        await db.LinkedAccounts
            .Where(a => a.Id == linkedAccountId && a.Credential == kept)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Credential, sealedAgain), ct) == 1;
}

/// <summary>Whether the reads of the owners' accesses fail to keep them sealed again with the current
/// key: said once when it starts, and once more when it is over, not at every read.</summary>
internal sealed class ResealTrouble(ILogger<ResealTrouble> logger)
{
    private int _failing;

    public void Said(Exception exception)
    {
        if (Interlocked.Exchange(ref _failing, 1) == 0)
        {
            logger.LogWarning(
                "a key given on a linked account, opened with the previous encryption key, could not be kept sealed with the current one: {Reason}; it was read all the same, and is tried again at its next read; not said again while it lasts",
                exception.Message.Split('\n', 2)[0].Trim());
        }
    }

    public void Over()
    {
        if (Interlocked.Exchange(ref _failing, 0) == 1)
        {
            logger.LogInformation("keys given on linked accounts are kept sealed with the current encryption key again");
        }
    }
}
