using Respawn.Accounts;

namespace Respawn.Accounts.Ports;

/// <summary>What an account shares with its group. Each answer is the whole of it, as it stands after the
/// request.</summary>
public interface ISharingService
{
    Task<Sharing> GetAsync(Guid accountId, CancellationToken ct);

    /// <summary>Shares the scope with the account's group; sharing it again keeps when it started.</summary>
    Task<Sharing> ShareAsync(Guid accountId, ShareScope scope, CancellationToken ct);

    /// <summary>Makes the scope private again: the group sees none of it from the next request on.</summary>
    Task<Sharing> UnshareAsync(Guid accountId, ShareScope scope, CancellationToken ct);

    /// <summary>"Not now" to the question "share your library?": asked again only for a member who joins
    /// after this answer.</summary>
    Task<Sharing> AnswerPromptAsync(Guid accountId, CancellationToken ct);
}
