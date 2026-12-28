namespace Respawn.Games.Ports;

/// <summary>The reading of the wished games' prices (<see cref="IPriceSource"/>), per country, apart from the
/// sync and the wishlists: whatever happens here, they go on.</summary>
public interface IPriceService
{
    /// <summary>The countries with wished games to read: read before today (the sync's day), never read, or
    /// whose discount ended since, in the country of an owner who wishes them; not tried less than
    /// <see cref="PriceSchedule.RetryAfter"/> ago in this process.</summary>
    Task<IReadOnlyList<string>> GetDueAsync(CancellationToken ct);

    /// <summary>Reads the prices of up to <see cref="PriceSchedule.EntriesPerTurn"/> wished games due in a
    /// country and keeps them, batch by batch, with the answers. Null when there is nothing to do: no game is
    /// due, the country is being read right now, or it was tried less than <see cref="PriceSchedule.RetryAfter"/>
    /// ago.</summary>
    Task<PricesRead?> ReadAsync(string country, CancellationToken ct);

    /// <summary>The country an owner's prices are in.</summary>
    Task<OwnerCountry> GetCountryAsync(Guid ownerId, CancellationToken ct);

    /// <summary>The prices a game had in an owner's country, the earliest first (<see cref="IPriceStore.ListHistoryAsync"/>),
    /// whether the owner wishes for it or not.</summary>
    Task<PriceHistory> GetHistoryAsync(Guid ownerId, Guid gameId, CancellationToken ct);

    /// <summary>Has an owner's prices read in a country from now on. What was read in another stays, and
    /// counts again if they come back to it.</summary>
    /// <exception cref="GamesException">Not a country (<see cref="GamesError.UnknownCountry"/>).</exception>
    Task<OwnerCountry> SetCountryAsync(Guid ownerId, string country, CancellationToken ct);
}
