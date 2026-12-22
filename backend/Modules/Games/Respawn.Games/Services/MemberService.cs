using Respawn.Accounts.Contracts;
using Respawn.Games.Ports;

namespace Respawn.Games.Services;

public sealed class MemberService(IShares shares, ILibraryService library, TimeProvider clock) : IMemberService
{
    public async Task<IReadOnlyList<Member>> GetMembersAsync(Guid viewerId, CancellationToken ct)
    {
        Dictionary<Guid, (string Name, HashSet<SharedScope> Scopes)> members = [];
        foreach (var scope in Enum.GetValues<SharedScope>())
        {
            foreach (var sharer in await shares.WhoSharesAsync(viewerId, scope, ct))
            {
                if (!members.TryGetValue(sharer.AccountId, out var member))
                {
                    member = (sharer.DisplayName, []);
                    members[sharer.AccountId] = member;
                }

                member.Scopes.Add(scope);
            }
        }

        // By the invariant culture, as Accounts orders each list: the same order whatever the thread's culture.
        return [.. members
            .OrderBy(each => each.Value.Name, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(each => each.Key)
            .Select(each => new Member(
                each.Key,
                each.Value.Name,
                each.Value.Scopes.Contains(SharedScope.Library),
                each.Value.Scopes.Contains(SharedScope.Opinions),
                each.Value.Scopes.Contains(SharedScope.Activity)))];
    }

    public async Task<MemberLibraryPage> GetLibraryAsync(Guid viewerId, Guid memberId, LibrarySort sort, int offset, int limit, CancellationToken ct)
    {
        if (sort == LibrarySort.LastPlayed)
        {
            throw new ArgumentOutOfRangeException(nameof(sort), sort, "The last session is the activity's, which the library does not show.");
        }

        var member = (await GetMembersAsync(viewerId, ct)).FirstOrDefault(each => each.AccountId == memberId);
        if (member is not { Library: true })
        {
            throw new GamesException(GamesError.UnknownMember);
        }

        var page = await library.GetLibraryAsync(memberId, sort, offset, limit, ct);
        var now = clock.GetUtcNow();
        return new MemberLibraryPage(member, page.Total, [.. page.Games.Select(game => SharedView.Of(game, member, now))]);
    }
}
