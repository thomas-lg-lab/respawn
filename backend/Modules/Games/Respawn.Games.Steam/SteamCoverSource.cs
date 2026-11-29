using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Respawn.Games.Ports;

namespace Respawn.Games.Steam;

/// <summary>
/// A Steam game's cover, the portrait image of the Steam library, and its library hero, the wide image
/// across the top of its page in the library (1920 x 620), from Steam's image host; and where Steam's
/// store says those images are (<c>IStoreBrowseService/GetItems</c> with its assets). Neither needs a
/// key, and none is sent: an image is public. A hero is looked for only where the store said.
///
/// An image is looked for where the store said, when it was asked, then at the two addresses every
/// game had before the store gave each image a folder of its own: <c>library_600x900.jpg</c>, and
/// <c>portrait.png</c>, the form of the oldest games. Where the store said comes first: for a game
/// whose artwork moved, the old address may still answer, with a blank image. A place the host says
/// has nothing (404), or something that is no image, is no cover; any other answer is a host that
/// could not be read, never a game without a cover.
///
/// Nothing Steam says is passed on as it is. An address is built from an app id made of digits and a
/// path of a known shape, on one host; an image is one by its first bytes, whatever its headers say.
/// </summary>
internal sealed partial class SteamCoverSource(SteamClient steam) : ICoverSource
{
    /// <summary>The client that asks Steam's store what anyone may ask: it never carries a key.</summary>
    public const string StoreClientName = "steam-store";

    /// <summary>The client that asks Steam's image host: it never carries a key.</summary>
    public const string ImagesClientName = "steam-images";

    /// <summary>The most an image may weigh. A cover is some tens of kilobytes, and the oldest, in
    /// PNG, a few hundred.</summary>
    public const int MaxImageBytes = 5 * 1024 * 1024;

    /// <summary>The folder of every app's images on Steam's image host.</summary>
    public static readonly Uri Images = new("https://shared.steamstatic.com/store_item_assets/steam/apps/");

    /// <summary>The most images asked of the image host at once, and so the most connections kept to
    /// it: a screen of covers asked for together waits its turn here, before the time the host has
    /// to answer starts, rather than opening as many connections to Steam.</summary>
    public const int MaxConnections = 16;

    /// <summary>How long the image host has to answer, body included.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Where every game's cover was before the store gave each image a folder of its own.</summary>
    private static readonly string[] FixedPaths = ["library_600x900.jpg", "portrait.png"];

    /// <summary>The turns at the image host. Never disposed: the source lives as long as the app.</summary>
    private readonly SemaphoreSlim _turns = new(MaxConnections, MaxConnections);

    public string Source => "steam";

    /// <summary>What <c>GetItems</c> takes in one request.</summary>
    public int PathsPerRequest => 50;

    public Task<Cover?> ReadCoverAsync(string externalId, string? path, CancellationToken ct) =>
        ReadAsync(externalId, path is not null && IsPath(path) ? [path, .. FixedPaths.Where(place => place != path)] : FixedPaths, ct);

    public Task<Cover?> ReadHeroAsync(string externalId, string? path, CancellationToken ct) =>
        ReadAsync(externalId, path is not null && IsPath(path) ? [path] : [], ct);

    /// <summary>The first image found at these places under the app's folder, in their order.</summary>
    private async Task<Cover?> ReadAsync(string externalId, string[] places, CancellationToken ct)
    {
        if (!IsAppId(externalId))
        {
            return null;
        }

        foreach (var place in places)
        {
            HttpStatusCode status;
            byte[]? bytes;
            await _turns.WaitAsync(ct);
            try
            {
                (status, bytes) = await steam.GetImageAsync($"{externalId}/{place}", ct);
            }
            finally
            {
                _turns.Release();
            }

            if (status == HttpStatusCode.OK)
            {
                // What is there and is no image is no cover: too large, or bytes that are not an
                // image whatever their headers say.
                if (bytes is not null && Cover.MediaTypeOf(bytes) is { } type)
                {
                    return new Cover(type, bytes);
                }
            }
            else if (status is not (HttpStatusCode.NotFound or HttpStatusCode.Gone))
            {
                // Refused, sent elsewhere, asked to come back: the host's trouble, or the
                // instance's with it. Saying "no cover" would be kept by every browser.
                throw new SourceException(
                    status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError
                        ? SourceError.Unavailable
                        : SourceError.Unreadable,
                    string.Create(CultureInfo.InvariantCulture, $"Steam's image host answered {(int)status}"));
            }
        }

        return null;
    }

    public async Task<IReadOnlyDictionary<string, ArtPaths>> ReadCoverPathsAsync(IReadOnlyCollection<string> externalIds, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(externalIds.Count, PathsPerRequest);
        string[] ids = [.. externalIds.Where(IsAppId).Distinct(StringComparer.Ordinal)];

        // What is no app id is no game of the store: said as such, without asking, so that it is not
        // asked about again at every sync.
        var none = externalIds.Where(id => !IsAppId(id)).Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, _ => ArtPaths.None, StringComparer.Ordinal);
        if (ids.Length == 0)
        {
            return none;
        }

        // The assets only: prices, tags and the rest are not asked for. The language and the country
        // are part of the question and change nothing of a path.
        var asked = new StringBuilder("{\"ids\":[")
            .AppendJoin(',', ids.Select(id => $"{{\"appid\":{id}}}"))
            .Append("],\"context\":{\"language\":\"english\",\"country_code\":\"US\"},\"data_request\":{\"include_assets\":true}}")
            .ToString();
        var body = await steam.GetOpenAsync("IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(asked), ct);
        var paths = Paths(body, ids);
        foreach (var id in none.Keys)
        {
            paths[id] = ArtPaths.None;
        }

        return paths;
    }

    /// <summary>What an answer says of the images' places, for the games asked about and no other: the
    /// cover's and the library hero's, each none when the game is named without it. A game the store does
    /// not know is named too, without success and without assets; a game the answer does not name is not
    /// in what is returned.</summary>
    private static Dictionary<string, ArtPaths> Paths(string body, string[] asked)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("response", out var response)
                || response.ValueKind != JsonValueKind.Object)
            {
                throw new SourceException(SourceError.Unreadable, "Steam's answer has no response");
            }

            var paths = new Dictionary<string, ArtPaths>(StringComparer.Ordinal);
            if (!response.TryGetProperty("store_items", out var items))
            {
                return paths;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("id", out var id)
                    || id.ValueKind != JsonValueKind.Number
                    || !id.TryGetUInt32(out var number)
                    || number.ToString(CultureInfo.InvariantCulture) is not { } appId
                    || !asked.Contains(appId, StringComparer.Ordinal))
                {
                    continue;
                }

                paths[appId] = item.TryGetProperty("success", out var success)
                    && success.ValueKind == JsonValueKind.Number
                    && success.TryGetInt32(out var code) && code == 1
                    && item.TryGetProperty("assets", out var assets)
                    && assets.ValueKind == JsonValueKind.Object
                        ? new ArtPaths(Asset(assets, "library_capsule"), Asset(assets, "library_hero"))
                        : ArtPaths.None;
            }

            return paths;

            static string? Asset(JsonElement assets, string name) =>
                assets.TryGetProperty(name, out var asset)
                && asset.ValueKind == JsonValueKind.String
                && asset.GetString() is { } path
                && IsPath(path)
                    ? path
                    : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new SourceException(SourceError.Unreadable, "Steam's answer could not be read", ex);
        }
    }

    /// <summary>Whether this is a Steam app id as Steam writes it. Nothing else goes in an address or
    /// in a question.</summary>
    private static bool IsAppId(string externalId) => StoreIds.IsSteamAppId(externalId);

    /// <summary>Whether this can be where a cover is, under an app's folder: an image file's name, in
    /// one folder at most, of letters, digits, dashes and underscores. Nothing else is kept, and
    /// nothing else goes in an address: no dot but the one before the extension, so no way up.</summary>
    private static bool IsPath(string path) => path.Length <= Limits.CoverPath && PathShape.IsMatch(path);

    [GeneratedRegex(@"\A(?:[A-Za-z0-9_-]{1,64}/)?[A-Za-z0-9_-]{1,64}\.(?:jpg|jpeg|png|webp)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PathShape { get; }
}
