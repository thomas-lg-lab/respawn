namespace Respawn.Games;

// What an account of a store wishes to buy, read once a day apart from the sync, which never depends on it.
// A wished game is a store entry of the catalogue like any other, so what is known of games reaches it; the
// wish itself is kept apart from ownership, per linked account, as the store said it at its last reading.

/// <summary>A store's wishlist of an account, as a connector read it.</summary>
/// <param name="Kind">Which of the source's answers this is, in the connector's words.</param>
/// <param name="TakenAt">When the source answered.</param>
/// <param name="Payload">The wishlist's answer as received, kept whole.</param>
/// <param name="Items">The games wished, in the store's words. Empty for a wishlist that is empty or that
/// the store does not show: a store may not tell the two apart.</param>
/// <param name="NameAnswers">The answers the games' names were read from, when the wishlist names none
/// itself: kept as the instance's.</param>
public sealed record WishlistReading(
    string Kind, DateTimeOffset TakenAt, string Payload, IReadOnlyList<WishedItem> Items, IReadOnlyList<SourceAnswer> NameAnswers);

/// <summary>One game of a wishlist, in the store's words.</summary>
/// <param name="ExternalId">The game's id in the store.</param>
/// <param name="Name">Its name, when the store gave one.</param>
/// <param name="Priority">Its rank in the wishlist as the account ordered it, 0 when it was never ordered.</param>
/// <param name="AddedAt">When it was wished, when the store says.</param>
public sealed record WishedItem(string ExternalId, string? Name, int Priority, DateTimeOffset? AddedAt);

/// <summary>One game of a wishlist, kept: the store entry it is in the catalogue.</summary>
public sealed record WishedEntry(Guid StoreEntryId, int Priority, DateTimeOffset? AddedAt);

/// <summary>A game an owner wishes for, through one or more of their linked accounts.</summary>
/// <param name="GameId">The catalogue game.</param>
/// <param name="Name">Its name, when the catalogue knows one.</param>
/// <param name="Priority">The best rank it has in the owner's wishlists (the lowest above 0), 0 when it
/// was never ordered in any.</param>
/// <param name="AddedAt">When it was first wished, when a store says.</param>
public sealed record WishedGame(Guid GameId, string? Name, int Priority, DateTimeOffset? AddedAt);

/// <summary>An owner's wishlist: its games, and when the last of their wishlists was read.</summary>
/// <param name="Games">The games wished, in no order.</param>
/// <param name="ReadAt">When a wishlist of the owner was last read; null while none was.</param>
public sealed record OwnerWishlist(IReadOnlyList<WishedGame> Games, DateTimeOffset? ReadAt);

/// <summary>The order of a wishlist.</summary>
public enum WishlistSort
{
    /// <summary>As the owner ordered it in their stores: the games they ranked first, by rank, then the
    /// others, the last wished first.</summary>
    Order,

    /// <summary>The closest to the owner's taste first (<see cref="NextGamesRanking.Outside"/>); the games the
    /// taste shares nothing with last, in <see cref="Order"/>.</summary>
    Fit,

    /// <summary>The biggest discount of today first; the games with none, or no price read, last, in
    /// <see cref="Fit"/>.</summary>
    Discount,
}

/// <summary>A part of an owner's wishlist, in its order.</summary>
/// <param name="Total">How many games the owner wishes for, or answer the wish, whatever part of them this page
/// holds.</param>
/// <param name="Wished">How many games the owner wishes for, whatever the wish.</param>
/// <param name="Games">The games of this page.</param>
/// <param name="ReadAt">When a wishlist of the owner was last read; null while none was.</param>
/// <param name="Country">The country the prices are in.</param>
/// <param name="Prices">The price of each game of the page in that country, by game; a game not read there yet
/// is left out.</param>
/// <param name="Fits">How each game of the page weighs against the owner's taste, by game.</param>
/// <param name="Lengths">How long each game of the page takes at a normal pace, in seconds, by game; a game nobody
/// said it of is left out.</param>
/// <param name="Unplayed">The games of the library never launched that are close to each game of the page
/// (<see cref="NextGamesRanking.Unplayed"/>), by game.</param>
/// <param name="SteamOs">Whether each game of the page runs on SteamOS, by game; a game no store rated is left
/// out.</param>
/// <param name="Wish">The wish as it was understood; null without one.</param>
public sealed record WishlistPage(
    int Total,
    int Wished,
    IReadOnlyList<WishedGame> Games,
    DateTimeOffset? ReadAt,
    OwnerCountry Country,
    IReadOnlyDictionary<Guid, GamePrice> Prices,
    IReadOnlyDictionary<Guid, OutsideGame> Fits,
    IReadOnlyDictionary<Guid, int> Lengths,
    IReadOnlyDictionary<Guid, IReadOnlyList<UnplayedGame>> Unplayed,
    IReadOnlyDictionary<Guid, SteamOsSupport> SteamOs,
    Wish? Wish);

/// <summary>How the reading of one linked account's wishlist ended.</summary>
/// <param name="Wished">How many games the wishlist holds; null when it could not be read.</param>
/// <param name="Error">Why the store could not be read, when it could not.</param>
/// <param name="Detail">What happened, in the connector's words, when it failed. Never a secret.</param>
public sealed record WishlistImport(int? Wished, SourceError? Error = null, string? Detail = null);

/// <summary>The rhythm of the wishlists' reading.</summary>
public static class WishlistSchedule
{
    /// <summary>How long after an attempt that failed the wishlist is asked again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);
}

/// <summary>The readings on their way, in this process, and when each linked account was last tried: one
/// reading of an account at a time, and none again before <see cref="WishlistSchedule.RetryAfter"/>. A
/// restart forgets it, and asks once more.</summary>
public sealed class WishlistGate : Gate<Guid>
{
    protected override Guid AccountOf(Guid tried) => tried;
}
