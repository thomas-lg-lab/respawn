namespace Respawn.Games.Ports;

/// <summary>The reading of the stores' wishlists (<see cref="IWishlistSource"/>), once a day and apart from
/// the sync: whatever happens here, the sync goes on.</summary>
public interface IWishlistService
{
    /// <summary>The linked accounts whose wishlist is still to read today (the sync's day, from <see cref="SyncSchedule.DayStartsAt"/> UTC), the earliest link first:
    /// those a connector can read, not read since the day began, and not tried less than
    /// <see cref="WishlistSchedule.RetryAfter"/> ago in this process.</summary>
    Task<IReadOnlyList<Guid>> GetDueAsync(CancellationToken ct);

    /// <summary>Reads a linked account's wishlist and keeps it, in one transaction: the answer as a snapshot,
    /// the games it names as store entries of the catalogue, and the wishes, which replace the last
    /// reading's. Null when there is nothing to do: the account is gone, is being read right now, or was
    /// tried less than <see cref="WishlistSchedule.RetryAfter"/> ago.</summary>
    Task<WishlistImport?> ReadAsync(Guid linkedAccountId, CancellationToken ct);

    /// <summary>A part of what an owner wishes for, through all their linked accounts: the games they ranked
    /// first, by rank, then the others, the last wished first; with each game's price in the owner's country,
    /// once it was read there.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A negative offset, or a limit under 1 or over
    /// <see cref="Limits.WishlistPage"/>.</exception>
    Task<WishlistPage> GetAsync(Guid ownerId, int offset, int limit, CancellationToken ct);
}
