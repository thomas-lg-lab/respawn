using Microsoft.EntityFrameworkCore;
using Respawn.Accounts.Contracts;

namespace Respawn.Accounts.Infrastructure.Persistence;

/// <summary>The contract another module asks through, read from the module's own tables.</summary>
internal sealed class EfShares(AccountsDbContext db) : IShares
{
    public async Task<IReadOnlyList<Sharer>> WhoSharesAsync(Guid viewerId, SharedScope scope, CancellationToken ct)
    {
        var word = scope switch
        {
            SharedScope.Library => ShareScope.Library,
            SharedScope.Opinions => ShareScope.Opinions,
            SharedScope.Activity => ShareScope.Activity,
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, null),
        };

        // Shared with a group the viewer is in, by an owner who is in it still.
        var sharers = await (from share in db.Shares
                             join viewer in db.GroupMemberships on share.GroupId equals viewer.GroupId
                             join owner in db.GroupMemberships on new { share.GroupId, UserId = share.OwnerId } equals new { owner.GroupId, owner.UserId }
                             join user in db.Users on share.OwnerId equals user.Id
                             where share.Scope == word && viewer.UserId == viewerId && share.OwnerId != viewerId
                             select new { user.Id, user.DisplayName })
            .Distinct()
            .AsNoTracking()
            .ToListAsync(ct);
        // By the invariant culture: the same order whatever the culture of the thread that asks.
        return [.. sharers.OrderBy(each => each.DisplayName, StringComparer.InvariantCultureIgnoreCase).ThenBy(each => each.Id).Select(each => new Sharer(each.Id, each.DisplayName))];
    }
}
