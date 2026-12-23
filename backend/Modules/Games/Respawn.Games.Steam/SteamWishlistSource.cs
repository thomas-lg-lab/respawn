using System.Globalization;
using System.Text;
using System.Text.Json;
using Respawn.Games.Ports;

namespace Respawn.Games.Steam;

/// <summary>
/// A Steam wishlist, read through the official Steam Web API (<c>IWishlistService/GetWishlist</c>), which
/// answers a public wishlist to anyone: the instance's key is never sent, an owner's own key is when they
/// gave one. The wishlist names no game: their names are asked of the store
/// (<c>IStoreBrowseService/GetItems</c>, no key) by batches.
///
/// The answers are handed over untouched, beside what they say. Steam dates a wish in seconds since 1970;
/// a wishlist that is empty or private is an empty <c>response</c>, the two told apart by nothing.
/// </summary>
internal sealed class SteamWishlistSource(SteamClient steam, TimeProvider clock) : IWishlistSource
{
    /// <summary>Which of Steam's answers a reading is: the name its snapshots are kept under.</summary>
    public const string Kind = "wishlist";

    /// <summary>The name the answers that name the wished games are kept under.</summary>
    public const string NamesKind = "wishlist-names";

    /// <summary>The most games named by one question to the store.</summary>
    public const int NamesPerQuestion = 50;

    public string Source => "steam";

    public async Task<WishlistReading> ReadWishlistAsync(string externalId, string? credential, CancellationToken ct)
    {
        SteamClient.CheckSteamId(externalId);

        var address = $"IWishlistService/GetWishlist/v1/?steamid={externalId}";
        string body;
        DateTimeOffset takenAt;
        if (credential is null)
        {
            takenAt = clock.GetUtcNow();
            body = await steam.GetOpenAsync(address, ct);
        }
        else
        {
            (body, takenAt) = await steam.GetAsync(address, credential, ct);
        }

        var items = Items(body);
        var (names, answers) = await NamesAsync([.. items.Select(item => item.ExternalId)], ct);
        return new WishlistReading(
            Kind,
            takenAt,
            body,
            [.. items.Select(item => item with { Name = names.GetValueOrDefault(item.ExternalId) })],
            answers);
    }

    /// <summary>The games a wishlist's answer lists, in its order.</summary>
    private static List<WishedItem> Items(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var response = Response(document);
            var items = new List<WishedItem>();
            if (!response.TryGetProperty("items", out var listed))
            {
                return items;
            }

            foreach (var item in listed.EnumerateArray())
            {
                var added = item.TryGetProperty("date_added", out var date) && date.GetInt64() > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(date.GetInt64())
                    : (DateTimeOffset?)null;
                items.Add(new WishedItem(
                    item.GetProperty("appid").GetUInt32().ToString(CultureInfo.InvariantCulture),
                    null,
                    item.TryGetProperty("priority", out var priority) ? priority.GetInt32() : 0,
                    added));
            }

            return items;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or ArgumentOutOfRangeException or OverflowException)
        {
            throw new SourceException(SourceError.Unreadable, "Steam's answer could not be read", ex);
        }
    }

    /// <summary>The names the store gives the games, asked by batches, with the answers they came in. A
    /// game the store does not know, names with nothing, or that a batch the store did not answer or
    /// answered unreadably holds, is left out.</summary>
    private async Task<(Dictionary<string, string> Names, List<SourceAnswer> Answers)> NamesAsync(string[] ids, CancellationToken ct)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var answers = new List<SourceAnswer>();
        foreach (var batch in ids.Chunk(NamesPerQuestion))
        {
            var asked = new StringBuilder("{\"ids\":[")
                .AppendJoin(',', batch.Select(id => $"{{\"appid\":{id}}}"))
                .Append("],\"context\":{\"language\":\"english\",\"country_code\":\"US\"}}")
                .ToString();
            var takenAt = clock.GetUtcNow();

            // A name is a convenience: the wishlist Steam answered is kept without it rather than lost,
            // and the next day's reading asks for it again.
            try
            {
                var body = await steam.GetOpenAsync("IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(asked), ct);
                answers.Add(new SourceAnswer(NamesKind, takenAt, body));
                foreach (var (id, name) in Names(body))
                {
                    names[id] = name;
                }
            }
            catch (SourceException)
            {
            }
        }

        return (names, answers);
    }

    private static IEnumerable<(string Id, string Name)> Names(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var response = Response(document);
            var named = new List<(string, string)>();
            if (!response.TryGetProperty("store_items", out var items))
            {
                return named;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (item.TryGetProperty("appid", out var appid)
                    && item.TryGetProperty("name", out var name)
                    && name.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(name.GetString()))
                {
                    named.Add((appid.GetUInt32().ToString(CultureInfo.InvariantCulture), name.GetString()!));
                }
            }

            return named;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new SourceException(SourceError.Unreadable, "Steam's store answer could not be read", ex);
        }
    }

    private static JsonElement Response(JsonDocument document) =>
        document.RootElement.ValueKind == JsonValueKind.Object
        && document.RootElement.TryGetProperty("response", out var response)
        && response.ValueKind == JsonValueKind.Object
            ? response
            : throw new SourceException(SourceError.Unreadable, "Steam's answer has no response");
}
