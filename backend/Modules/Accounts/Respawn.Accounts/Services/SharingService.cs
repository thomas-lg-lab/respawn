using Respawn.Accounts;
using Respawn.Accounts.Ports;

namespace Respawn.Accounts.Services;

/// <summary>Who shares what. A share targets the default group, the only one there is: the group is
/// created first, in the same transaction, should it be missing, so that a share is never lost. The
/// account's own membership is left to the schedule.</summary>
public sealed class SharingService(
    IUnitOfWork unitOfWork,
    IShareStore shares,
    IGroupDirectory groups,
    TimeProvider clock) : ISharingService
{
    public Task<Sharing> GetAsync(Guid accountId, CancellationToken ct) => ReadAsync(accountId, ct);

    public Task<Sharing> ShareAsync(Guid accountId, ShareScope scope, CancellationToken ct) =>
        unitOfWork.RunAsync(
            serialiseRegistrations: false,
            async () =>
            {
                await groups.EnsureDefaultGroupAsync(AccountService.DefaultGroupName, ct);
                var now = clock.GetUtcNow();
                await shares.ShareAsync(accountId, scope, now, ct);
                if (scope == ShareScope.Library)
                {
                    // The question is answered: made private again later, the library is asked about only
                    // for someone who joins after.
                    await shares.AnswerPromptAsync(accountId, now, ct);
                }

                return await ReadAsync(accountId, ct);
            },
            ct);

    public Task<Sharing> UnshareAsync(Guid accountId, ShareScope scope, CancellationToken ct) =>
        unitOfWork.RunAsync(
            serialiseRegistrations: false,
            async () =>
            {
                await shares.UnshareAsync(accountId, scope, ct);
                return await ReadAsync(accountId, ct);
            },
            ct);

    public Task<Sharing> AnswerPromptAsync(Guid accountId, CancellationToken ct) =>
        unitOfWork.RunAsync(
            serialiseRegistrations: false,
            async () =>
            {
                await shares.AnswerPromptAsync(accountId, clock.GetUtcNow(), ct);
                return await ReadAsync(accountId, ct);
            },
            ct);

    private async Task<Sharing> ReadAsync(Guid accountId, CancellationToken ct) =>
        Sharing.Of(
            await shares.SharedAsync(accountId, ct),
            await shares.DefaultGroupAsync(accountId, AccountService.DefaultGroupName, ct),
            await shares.PromptAnsweredAtAsync(accountId, ct));
}
