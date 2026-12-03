using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Respawn.Games.Igdb;

/// <summary>
/// IGDB's image host: a cover by the <c>image_id</c> IGDB gives it, in the size the library shows
/// (<c>cover_big_2x</c>, 528 x 748), and an artwork in the size of a page's width (<c>1080p</c>,
/// 1920 x 1080). The images are public: no token, no client id is sent.
///
/// Nothing IGDB says is passed on as it is. An address is built from an image id of a known shape, on
/// one host; an image is one by its first bytes, whatever its headers say. A place the host says has
/// nothing (404) is no cover; any other answer is a host that could not be read.
/// </summary>
internal sealed partial class IgdbImages(IHttpClientFactory http, TimeProvider clock)
{
    /// <summary>The client that asks the image host: it never carries a token.</summary>
    public const string ClientName = "igdb-images";

    /// <summary>Where the images are, by size.</summary>
    public static readonly Uri Host = new("https://images.igdb.com/igdb/image/upload/");

    /// <summary>The size a cover is asked in: twice the 264 x 374 of <c>cover_big</c>.</summary>
    public const string CoverSize = "t_cover_big_2x";

    /// <summary>The size an artwork is asked in: the width of Steam's library hero.</summary>
    public const string ArtworkSize = "t_1080p";

    /// <summary>The most an image may weigh: a cover is some tens of kilobytes, an artwork some hundreds.</summary>
    public const int MaxImageBytes = 5 * 1024 * 1024;

    /// <summary>The most images asked at once, and so the most connections kept to the host.</summary>
    public const int MaxConnections = 16;

    /// <summary>How long the host has to answer, body included.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>The turns at the host. Never disposed: the source lives as long as the app.</summary>
    private readonly SemaphoreSlim _turns = new(MaxConnections, MaxConnections);

    /// <summary>The cover of this id, or null when the host has none.</summary>
    /// <exception cref="SourceException">The host could not be read.</exception>
    public Task<Cover?> ReadCoverAsync(string imageId, CancellationToken ct) => ReadAsync(CoverSize, imageId, ct);

    /// <summary>The artwork of this id, or null when the host has none.</summary>
    /// <exception cref="SourceException">The host could not be read.</exception>
    public Task<Cover?> ReadArtworkAsync(string imageId, CancellationToken ct) => ReadAsync(ArtworkSize, imageId, ct);

    private async Task<Cover?> ReadAsync(string size, string imageId, CancellationToken ct)
    {
        if (!IdShape.IsMatch(imageId))
        {
            return null;
        }

        await _turns.WaitAsync(ct);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{size}/{imageId}.jpg");
            using var client = http.CreateClient(ClientName);
            var answer = await SourceHttp.SendAsync(client, request, MaxImageBytes, Patience, clock, "IGDB's image host", ct);
            if (answer.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return null;
            }

            if (answer.Status != HttpStatusCode.OK)
            {
                throw new SourceException(
                    SourceHttp.ErrorOf(answer.Status, accessSent: false),
                    string.Create(CultureInfo.InvariantCulture, $"IGDB's image host answered {(int)answer.Status}"));
            }

            // What is there and is no image is no cover: too large, or bytes that are not an image
            // whatever their headers say.
            return answer.Bytes is { } bytes && Cover.MediaTypeOf(bytes) is { } type
                ? new Cover(type, bytes)
                : null;
        }
        finally
        {
            _turns.Release();
        }
    }

    /// <summary>IGDB's image ids: letters and digits, such as <c>co1wyy</c>.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdShape { get; }
}
