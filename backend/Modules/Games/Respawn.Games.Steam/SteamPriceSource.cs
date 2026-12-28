using System.Globalization;
using System.Text;
using System.Text.Json;
using Respawn.Games.Ports;

namespace Respawn.Games.Steam;

/// <summary>
/// What Steam's store asks for its games in a country, as its pages show it: the price, the discount and when it
/// ends, the lowest of 30 days, and the players' reviews (<c>IStoreBrowseService/GetItems</c> with
/// <c>include_all_purchase_options</c> and <c>include_reviews</c>). That answer names no currency, and a country's
/// is not always its own (Steam sells in dollars in much of Latin America), so the currency is read from the
/// store's details of the priced games (<c>store.steampowered.com/api/appdetails</c>). Neither takes a key, and
/// none is sent; neither is in Valve's documentation, and the Steam Web API's terms apply.
///
/// Nothing Steam says is kept as it is: a price is a whole number of cents, a share a percentage, a currency
/// three capital letters; anything else is left out.
/// </summary>
internal sealed class SteamPriceSource(SteamClient steam, TimeProvider clock) : IPriceSource
{
    /// <summary>The store's own host, which the details of a game are asked of.</summary>
    public static readonly Uri Shop = new("https://store.steampowered.com/");

    public const string ShopClientName = "steam-shop";

    /// <summary>What <c>GetItems</c> says of a game it answered about.</summary>
    private const long Known = 1;

    /// <summary>What <c>GetItems</c> says of a game the store does not know, or no longer shows.</summary>
    private const long Unknown = 15;

    public string Source => "steam";

    /// <summary>What <c>GetItems</c> takes in one request.</summary>
    public int GamesPerRequest => 50;

    public async Task<PriceReading> ReadPricesAsync(string country, IReadOnlyCollection<string> externalIds, string? currency, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(externalIds.Count, GamesPerRequest);
        if (StoreCountries.Normalize(country) != country)
        {
            throw new ArgumentException("not a country, as ISO 3166 two capital letters", nameof(country));
        }

        string[] ids = [.. externalIds.Where(StoreIds.IsSteamAppId).Distinct(StringComparer.Ordinal)];
        if (ids.Length == 0)
        {
            return new PriceReading([], new Dictionary<string, PriceItem>());
        }

        // English whatever the country: the language changes nothing of a price, and the reviews' share is the
        // store's, every language counted.
        var asked = new StringBuilder("{\"ids\":[")
            .AppendJoin(',', ids.Select(id => $"{{\"appid\":{id}}}"))
            .Append(CultureInfo.InvariantCulture, $"],\"context\":{{\"language\":\"english\",\"country_code\":\"{country}\"}},")
            .Append("\"data_request\":{\"include_all_purchase_options\":true,\"include_reviews\":true}}")
            .ToString();
        var takenAt = clock.GetUtcNow();
        var body = await steam.GetOpenAsync("IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(asked), ct);
        var said = Items(body, ids);
        List<SourceAnswer> answers = [new("prices", takenAt, body)];

        string[] priced = [.. said.Where(item => item.Value.Cents is not null).Select(item => item.Key)];
        if (currency is null && priced.Length > 0)
        {
            // Every priced game in the one question: the details of some name no price (one sold only in a
            // bundle, say), and one of those alone would leave the whole country without a currency.
            var currencyAt = clock.GetUtcNow();
            var details = await steam.GetShopAsync(
                $"api/appdetails?appids={string.Join(',', priced)}&cc={country.ToLowerInvariant()}&filters=price_overview", ct);
            answers.Add(new SourceAnswer("price-currency", currencyAt, details));
            currency = Currency(details, priced);
        }

        return new PriceReading(
            answers, said.ToDictionary(item => item.Key, item => item.Value.With(currency), StringComparer.Ordinal), currency);
    }

    /// <summary>What an answer says of each game asked about and named in it: a game it does not name, or could
    /// not answer about, is left out; one the store does not sell there, or does not know, has no price.</summary>
    private static Dictionary<string, Said> Items(string body, string[] asked)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("response", out var response)
                || response.ValueKind != JsonValueKind.Object)
            {
                throw new SourceException(SourceError.Unreadable, "Steam's answer has no response");
            }

            var items = new Dictionary<string, Said>(StringComparer.Ordinal);
            if (!response.TryGetProperty("store_items", out var storeItems) || storeItems.ValueKind != JsonValueKind.Array)
            {
                return items;
            }

            foreach (var item in storeItems.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || Number(item, "id") is not { } id
                    || id.ToString(CultureInfo.InvariantCulture) is not { } appId
                    || !asked.Contains(appId, StringComparer.Ordinal))
                {
                    continue;
                }

                var success = Number(item, "success");
                if (success is not (Known or Unknown))
                {
                    continue;
                }

                var (percent, count) = Reviews(item);
                if (success == Unknown)
                {
                    items[appId] = new Said(null, false, percent, count);
                    continue;
                }

                var free = item.TryGetProperty("is_free", out var isFree) && isFree.ValueKind == JsonValueKind.True;
                items[appId] = free ? new Said(null, true, percent, count) : new Said(Option(item), false, percent, count);
            }

            return items;
        }
        catch (JsonException)
        {
            throw new SourceException(SourceError.Unreadable, "Steam's answer is not JSON");
        }
    }

    /// <summary>The game sold alone, the cheapest way when it is sold so more than once; the store's best offer
    /// when it is sold only in a bundle; null when it is not sold.</summary>
    private static Cents? Option(JsonElement item)
    {
        var alone = item.TryGetProperty("purchase_options", out var options) && options.ValueKind == JsonValueKind.Array
            ? options.EnumerateArray()
                .Where(option => option.ValueKind == JsonValueKind.Object && Number(option, "included_game_count") is null or 1)
                .Select(Offer)
                .OfType<Cents>()
                .OrderBy(cents => cents.Final)
                .FirstOrDefault()
            : null;
        return alone
            ?? (item.TryGetProperty("best_purchase_option", out var best) && best.ValueKind == JsonValueKind.Object ? Offer(best) : null);
    }

    private static Cents? Offer(JsonElement option)
    {
        if (Number(option, "final_price_in_cents") is not { } final || final < 0)
        {
            return null;
        }

        var original = Number(option, "original_price_in_cents") is { } given && given >= final ? given : final;
        var discount = Number(option, "discount_pct") is { } pct and >= 0 and <= 100 ? (int)pct : 0;
        DateTimeOffset? endsAt = option.TryGetProperty("active_discounts", out var discounts) && discounts.ValueKind == JsonValueKind.Array
            ? discounts.EnumerateArray()
                .Select(active => active.ValueKind == JsonValueKind.Object ? Number(active, "discount_end_date") : null)
                .Where(end => end is > 0 and < 253402300799)
                .Select(end => (DateTimeOffset?)DateTimeOffset.FromUnixTimeSeconds(end!.Value))
                .Min()
            : null;
        var lowest = Number(option, "lowest_recent_price_in_cents") is { } low && low >= 0 ? low : (long?)null;
        return new Cents(final, original, discount, discount > 0 ? endsAt : null, lowest);
    }

    private static (int? Percent, int? Count) Reviews(JsonElement item) =>
        item.TryGetProperty("reviews", out var reviews)
        && reviews.ValueKind == JsonValueKind.Object
        && reviews.TryGetProperty("summary_filtered", out var summary)
        && summary.ValueKind == JsonValueKind.Object
        && Number(summary, "percent_positive") is { } percent and >= 0 and <= 100
        && Number(summary, "review_count") is { } count and >= 0 and <= int.MaxValue
            ? ((int)percent, (int)count)
            : (null, null);

    /// <summary>The currency the store's details give the price of these games in: the first that names one.</summary>
    private static string Currency(string body, string[] appIds)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && appIds.Select(appId => CurrencyOf(document.RootElement, appId)).FirstOrDefault(code => code is not null) is { } currency)
            {
                return currency;
            }
        }
        catch (JsonException)
        {
        }

        throw new SourceException(SourceError.Unreadable, "Steam's details of the games name no currency");
    }

    private static string? CurrencyOf(JsonElement details, string appId) =>
        details.TryGetProperty(appId, out var app)
        && app.ValueKind == JsonValueKind.Object
        && app.TryGetProperty("data", out var data)
        && data.ValueKind == JsonValueKind.Object
        && data.TryGetProperty("price_overview", out var overview)
        && overview.ValueKind == JsonValueKind.Object
        && overview.TryGetProperty("currency", out var currency)
        && currency.ValueKind == JsonValueKind.String
        && currency.GetString() is { Length: 3 } code
        && code.All(char.IsAsciiLetterUpper)
            ? code
            : null;

    /// <summary>A whole number, as Steam writes some (a number) or others (a text of digits).</summary>
    private static long? Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.Number when value.TryGetInt64(out var number) => number,
                JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) => number,
                _ => null,
            }
            : null;

    /// <summary>A price in cents, before its currency is known.</summary>
    private sealed record Cents(long Final, long Original, int DiscountPercent, DateTimeOffset? DiscountEndsAt, long? LowestRecent);

    /// <summary>What the answer says of a game, before its currency is known.</summary>
    private sealed record Said(Cents? Cents, bool Free, int? ReviewPercent, int? ReviewCount)
    {
        public PriceItem With(string? currency) =>
            new(
                Cents is { } cents && currency is not null
                    ? new StorePrice(currency, cents.Final, cents.Original, cents.DiscountPercent, cents.DiscountEndsAt, cents.LowestRecent)
                    : null,
                Free,
                ReviewPercent,
                ReviewCount);
    }
}
