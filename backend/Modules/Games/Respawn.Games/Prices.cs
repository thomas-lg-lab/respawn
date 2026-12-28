using System.Globalization;

namespace Respawn.Games;

// What a wished game costs, read apart from the sync and the wishlists, per country: a store prices a game by
// the country it sells it in, in that country's currency. Only the wished games are asked about. What is kept
// is the price as it stands at the last reading, and each price a game had and for how long: a reading that
// finds the same price keeps nothing new.

/// <summary>A store's price for one game in one country, in its smallest unit (cents).</summary>
/// <param name="Currency">The currency, as its ISO 4217 code (EUR, USD).</param>
/// <param name="Final">What the game costs today.</param>
/// <param name="Original">What it costs without a discount.</param>
/// <param name="DiscountPercent">The discount today, 0 without one.</param>
/// <param name="DiscountEndsAt">When today's discount ends, when the store says.</param>
/// <param name="LowestRecent">The lowest it cost in the store's own recent past (30 days for Steam), when the
/// store says.</param>
public sealed record StorePrice(
    string Currency, long Final, long Original, int DiscountPercent, DateTimeOffset? DiscountEndsAt, long? LowestRecent);

/// <summary>What a store says of one game in one country, as a connector read it.</summary>
/// <param name="Price">Its price; null when it is free, or not sold there.</param>
/// <param name="Free">Whether it is free to play.</param>
/// <param name="ReviewPercent">The share of its players' reviews that are positive, when the store says.</param>
/// <param name="ReviewCount">How many reviews that share is of, when the store says.</param>
public sealed record PriceItem(StorePrice? Price, bool Free, int? ReviewPercent, int? ReviewCount);

/// <summary>What a store answered of the prices of some games in one country.</summary>
/// <param name="Answers">The answers, as received, kept as the instance's.</param>
/// <param name="Items">What it says of each game it names, by the game's id in the store. A game it does not
/// name, or could not answer about, keeps what was known of it.</param>
/// <param name="Currency">The country's currency, when the reading has a price to say it of: given back to the
/// readings after it in the same turn, which need not ask it again.</param>
public sealed record PriceReading(IReadOnlyList<SourceAnswer> Answers, IReadOnlyDictionary<string, PriceItem> Items, string? Currency = null);

/// <summary>A wished store entry whose price is to be read in a country.</summary>
public sealed record PriceDue(Guid StoreEntryId, string ExternalId);

/// <summary>What one reading says of one store entry it asked about; no item when the answer left it out.</summary>
public sealed record PriceRecord(Guid StoreEntryId, PriceItem? Item);

/// <summary>A game's price in an owner's country, as the last reading left it, with what is known of its
/// past there.</summary>
/// <param name="Price">Its price; null when it is free, or not sold there.</param>
/// <param name="Free">Whether it is free to play.</param>
/// <param name="LowestSeen">The lowest it cost since it was first read in that country, in the currency of
/// <paramref name="Price"/>; null without a price.</param>
/// <param name="LowestSeenAt">The last reading that found it at that price.</param>
/// <param name="Since">When it began costing what it costs today.</param>
/// <param name="ReadAt">When it was last read.</param>
/// <param name="ReviewPercent">The share of its players' reviews that are positive, when the store says.</param>
/// <param name="ReviewCount">How many reviews that share is of, when the store says.</param>
public sealed record GamePrice(
    StorePrice? Price,
    bool Free,
    long? LowestSeen,
    DateTimeOffset? LowestSeenAt,
    DateTimeOffset? Since,
    DateTimeOffset ReadAt,
    int? ReviewPercent,
    int? ReviewCount);

/// <summary>A price a game had in a country, from the reading that found it first to the one that found it
/// changed.</summary>
/// <param name="Currency">ISO 4217.</param>
/// <param name="Final">What it cost, in the currency's smallest unit.</param>
/// <param name="Original">What it cost without a discount.</param>
/// <param name="DiscountPercent">Its discount, 0 without one.</param>
/// <param name="StartedAt">The reading that found it first.</param>
/// <param name="LastSeenAt">The last reading that found it.</param>
/// <param name="EndedAt">The reading that found it changed, or the game free or no longer sold; null while it
/// holds.</param>
public sealed record PricePeriod(
    string Currency, long Final, long Original, int DiscountPercent, DateTimeOffset StartedAt, DateTimeOffset LastSeenAt, DateTimeOffset? EndedAt);

/// <summary>The prices a game had in an owner's country, the earliest first.</summary>
/// <param name="Country">The owner's country.</param>
/// <param name="Periods">Each price, of the store entry it costs least through today, as
/// <see cref="GamePrice"/> is, or of one that had a price when it is free or no longer sold; none while it was never read there with a price.</param>
public sealed record PriceHistory(OwnerCountry Country, IReadOnlyList<PricePeriod> Periods);

/// <summary>How a turn of the prices' reading ended, for one country.</summary>
/// <param name="Read">How many store entries the store spoke of.</param>
/// <param name="Error">Why the store could not be read, when it could not.</param>
/// <param name="Detail">What happened, in the connector's words, when it failed. Never a secret.</param>
public sealed record PricesRead(int Read, SourceError? Error = null, string? Detail = null);

/// <summary>An owner's country for prices: the one they chose, or the instance's while they chose none.</summary>
/// <param name="Country">The country, as its ISO 3166 two letters, upper case.</param>
/// <param name="Chosen">Whether the owner chose it.</param>
public sealed record OwnerCountry(string Country, bool Chosen);

/// <summary>The instance's country for prices, for the accounts that chose none.</summary>
/// <param name="Country">ISO 3166 two letters, upper case.</param>
public sealed record PriceOptions(string Country = PriceOptions.DefaultCountry)
{
    /// <summary>The country of an instance told none: Steam's own, when it is asked none.</summary>
    public const string DefaultCountry = "US";
}

/// <summary>The countries a price may be asked for.</summary>
public static class StoreCountries
{
    /// <summary>The country as the app keeps it (two letters, upper case), when it is one the runtime knows as
    /// a country; null otherwise. Nothing else is ever sent to a store.</summary>
    public static string? Normalize(string? country)
    {
        if (country is not { Length: 2 } || !country.All(char.IsAsciiLetter))
        {
            return null;
        }

        var code = country.ToUpperInvariant();
        try
        {
            return new RegionInfo(code).TwoLetterISORegionName == code ? code : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>The rhythm of the prices' reading.</summary>
public static class PriceSchedule
{
    /// <summary>How long after an attempt that failed a country is asked again, and a game after an answer that
    /// left it out or still gave a discount that ended.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>The most store entries asked about in one turn, per country: a wishlist read for the first time
    /// is spread over several turns.</summary>
    public const int EntriesPerTurn = 200;

    /// <summary>What is due at that moment: an entry read before the day began (the sync's day), or never, or
    /// whose discount ended since it was read.</summary>
    public static DateTimeOffset DueBefore(DateTimeOffset now) => SyncSchedule.DayOf(now);
}

/// <summary>The questions on their way, in this process, and when each country could last not be asked: one
/// at a time per country, and not again before <see cref="PriceSchedule.RetryAfter"/>. A restart forgets it,
/// and asks once more.</summary>
public sealed class PriceGate : StoreGate
{
    private readonly Dictionary<string, DateTimeOffset> _failed = [];

    public override DateTimeOffset? FailedAt(string country)
    {
        lock (_failed)
        {
            return _failed.TryGetValue(country, out var at) ? at : null;
        }
    }

    public void Failed(string country, DateTimeOffset at)
    {
        lock (_failed)
        {
            _failed[country] = at;
        }
    }

    public void Succeeded(string country)
    {
        lock (_failed)
        {
            _failed.Remove(country);
        }
    }
}
