using System.Net;

namespace Respawn.Games.Steam;

/// <summary>
/// How the connector asks Steam anything: the key (the one handed over, or the instance's), in a
/// header, for what needs one and for nothing else; the time Steam has to answer; the size and the
/// encoding of the answer; and what a refusal means. Read-only: nothing is ever written to Steam.
/// </summary>
internal sealed class SteamClient(IHttpClientFactory http, Func<SteamOptions> options, TimeProvider clock)
{
    /// <summary>Checks a SteamID as Steam writes it: the 17 digits of its 64-bit form. Nothing else goes
    /// in an address.</summary>
    public static void CheckSteamId(string externalId)
    {
        if (externalId is not { Length: 17 } || !externalId.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("a Steam account is named by its 17-digit SteamID", nameof(externalId));
        }
    }

    /// <summary>Asks Steam, and returns its answer as text with the moment it answered.</summary>
    /// <param name="address">The method and its parameters, relative to <see cref="SteamLibrarySource.Api"/>;
    /// never the key.</param>
    /// <param name="credential">The owner's own key, or null for the instance's.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">Steam could not be read.</exception>
    public async Task<(string Body, DateTimeOffset TakenAt)> GetAsync(string address, string? credential, CancellationToken ct)
    {
        // The owner's own key when one is handed over, the instance's otherwise.
        var key = credential?.Trim()
            ?? options().Resolve()
            ?? throw new SourceException(SourceError.NotConfigured, "the instance has no Steam Web API key");
        if (!SteamOptions.IsKey(key))
        {
            // Never sent anywhere, and never quoted.
            throw new SourceException(
                SourceError.NotConfigured,
                credential is null
                    ? "what the instance was given as its Steam Web API key is not one: a key is letters and digits"
                    : "what was given as a Steam Web API key is not one: a key is letters and digits");
        }

        var answer = await SendAsync(SteamLibrarySource.HttpClientName, address, key, SteamLibrarySource.MaxAnswerBytes, SteamLibrarySource.Patience, ct);
        if (answer.Status != HttpStatusCode.OK)
        {
            throw Refusal(answer.Status, credential is null ? "the instance's key" : "the key given on this account");
        }

        return (Text(answer), answer.TakenAt);
    }

    /// <summary>Asks Steam what it says to anyone, and returns its answer as text: no key is sent,
    /// neither the instance's nor an owner's.</summary>
    /// <param name="address">The method and its parameters, relative to <see cref="SteamLibrarySource.Api"/>.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">Steam could not be read.</exception>
    public async Task<string> GetOpenAsync(string address, CancellationToken ct)
    {
        var answer = await SendAsync(SteamCoverSource.StoreClientName, address, null, SteamLibrarySource.MaxAnswerBytes, SteamLibrarySource.Patience, ct);
        if (answer.Status != HttpStatusCode.OK)
        {
            throw Refusal(answer.Status, refused: null);
        }

        return Text(answer);
    }

    /// <summary>Asks Steam's store host for a page of its own API, with no key.</summary>
    /// <param name="address">The page and its parameters, relative to <see cref="SteamPriceSource.Shop"/>.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">Steam could not be read.</exception>
    public async Task<string> GetShopAsync(string address, CancellationToken ct)
    {
        var answer = await SendAsync(SteamPriceSource.ShopClientName, address, null, SteamLibrarySource.MaxAnswerBytes, SteamLibrarySource.Patience, ct);
        if (answer.Status != HttpStatusCode.OK)
        {
            throw Refusal(answer.Status, refused: null);
        }

        return Text(answer);
    }

    /// <summary>Asks Steam's image host for a file, with no key. Whatever it answers is handed over:
    /// what an answer other than a file means is the caller's to say. The bytes are there when Steam
    /// answered 200 with no more than <see cref="SteamCoverSource.MaxImageBytes"/>.</summary>
    /// <param name="address">The file, relative to <see cref="SteamCoverSource.Images"/>.</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">Steam did not answer.</exception>
    public async Task<(HttpStatusCode Status, byte[]? Bytes)> GetImageAsync(string address, CancellationToken ct)
    {
        var answer = await SendAsync(SteamCoverSource.ImagesClientName, address, null, SteamCoverSource.MaxImageBytes, SteamCoverSource.Patience, ct);
        return (answer.Status, answer.Bytes);
    }

    /// <summary>Steam's answer as text.</summary>
    private static string Text(HttpAnswer answer) => SourceHttp.Text(answer, SteamLibrarySource.MaxAnswerBytes, "Steam");

    /// <summary>One question to one of Steam's hosts: the key in a header when there is one, the time
    /// Steam has to answer, and the answer's bytes when it is a 200 of an accepted size.</summary>
    private async Task<HttpAnswer> SendAsync(string clientName, string address, string? key, int maxBytes, TimeSpan patience, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (key is not null)
        {
            request.Headers.Add(SteamLibrarySource.KeyHeader, key);
        }

        using var client = http.CreateClient(clientName);
        return await SourceHttp.SendAsync(client, request, maxBytes, patience, clock, "Steam", ct);
    }

    /// <summary>What an answer other than 200 means.</summary>
    /// <param name="status">Steam's answer.</param>
    /// <param name="refused">The key Steam refused when it says so; null when none was sent.</param>
    private static SourceException Refusal(HttpStatusCode status, string? refused) => SourceHttp.Refusal("Steam", status, refused);
}
