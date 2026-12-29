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

    /// <summary>A part of what an owner wishes for, through all their linked accounts, in the order asked for;
    /// with each game's price in the owner's country, once it was read there, and how it weighs against the
    /// taste of the owner's library, how long it takes, and the games of the library never launched that are close to
    /// it. With a wish, the games that answer it instead, the best answer first, of
    /// the lengths it says, as the next games answer one.</summary>
    /// <param name="wish">What the owner feels like playing, in their words (<see cref="Wishes.Read"/>); null, or
    /// nothing but spaces, for none.</param>
    /// <exception cref="ArgumentOutOfRangeException">A negative offset, a limit under 1 or over
    /// <see cref="Limits.WishlistPage"/>, or a wish longer than <see cref="Wishes.MostCharacters"/>.</exception>
    Task<WishlistPage> GetAsync(Guid ownerId, WishlistSort sort, string? wish, int offset, int limit, CancellationToken ct);
}
