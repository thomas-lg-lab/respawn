using System.Globalization;
using System.Net;
using System.Text;

namespace Respawn.Games;

/// <summary>What a connector does the same way with any source it asks over HTTP: the time the source
/// has to answer, the size of the answer, counted on the way, and what an answer other than 200 means.
/// The connectors keep their own hosts, headers and words; only the .NET base library is used here.</summary>
public static class SourceHttp
{
    /// <summary>Sources answer in UTF-8, whatever their headers say; bytes that are not UTF-8 are refused
    /// rather than replaced.</summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Sends one request and reads its answer: the bytes when it is a 200 of no more than
    /// <paramref name="maxBytes"/>, read here rather than by the client so that the size is counted on
    /// the way and the charset the headers name is never trusted.</summary>
    /// <param name="client">The client of the host asked.</param>
    /// <param name="request">The request, with its headers.</param>
    /// <param name="maxBytes">The most the answer may weigh.</param>
    /// <param name="patience">How long the source has to answer, body included.</param>
    /// <param name="clock">Says when the source answered.</param>
    /// <param name="who">Who is asked, as a trouble says it: "Steam", "IGDB's image host".</param>
    /// <param name="ct">Gives up.</param>
    /// <exception cref="SourceException">No connection, an answer cut short, or the source taking too
    /// long. A caller that gave up is not a failure of the source: its cancellation goes through as it
    /// is.</exception>
    public static async Task<HttpAnswer> SendAsync(
        HttpClient client, HttpRequestMessage request, int maxBytes, TimeSpan patience, TimeProvider clock, string who, CancellationToken ct)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waiting.CancelAfter(patience);
        try
        {
            using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, waiting.Token);
            var takenAt = clock.GetUtcNow();
            return answer.StatusCode == HttpStatusCode.OK
                ? new HttpAnswer(answer.StatusCode, await BodyAsync(answer, maxBytes, waiting.Token), takenAt)
                : new HttpAnswer(answer.StatusCode, null, takenAt);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested
            && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            throw new SourceException(SourceError.Unavailable, $"{who} did not answer", ex);
        }
    }

    /// <summary>A 200's bytes as text.</summary>
    /// <param name="answer">The answer, a 200.</param>
    /// <param name="maxBytes">The most it was allowed to weigh, as it was asked.</param>
    /// <param name="who">Who answered, as a trouble says it.</param>
    /// <exception cref="SourceException">The answer was larger than allowed, or is not UTF-8.</exception>
    public static string Text(HttpAnswer answer, int maxBytes, string who)
    {
        if (answer.Bytes is null)
        {
            throw new SourceException(
                SourceError.Unreadable,
                string.Create(CultureInfo.InvariantCulture, $"{who}'s answer is larger than {maxBytes / (1024 * 1024)} MB"));
        }

        try
        {
            return Utf8.GetString(answer.Bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new SourceException(SourceError.Unreadable, $"{who}'s answer is not text", ex);
        }
    }

    /// <summary>What an answer other than 200 means: a refusal of what was sent (401, 403) when a key or
    /// a token was, a source to come back to later (408, 429, 5xx), and otherwise an answer the
    /// connector does not understand.</summary>
    /// <param name="status">The source's answer.</param>
    /// <param name="accessSent">Whether the request carried a key or a token: without one, nothing of the
    /// instance's access can have been refused.</param>
    public static SourceError ErrorOf(HttpStatusCode status, bool accessSent) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden when accessSent => SourceError.Refused,
        HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError => SourceError.Unavailable,
        _ => SourceError.Unreadable,
    };

    /// <summary>An answer other than 200, said as a connector says it.</summary>
    /// <param name="who">Who answered.</param>
    /// <param name="status">Its answer.</param>
    /// <param name="refused">What it refused when it says so: the key or the token sent; null when none
    /// was.</param>
    public static SourceException Refusal(string who, HttpStatusCode status, string? refused)
    {
        var code = (int)status;
        var error = ErrorOf(status, accessSent: refused is not null);
        return new SourceException(error, error switch
        {
            SourceError.Refused => string.Create(CultureInfo.InvariantCulture, $"{who} refused {refused} ({code})"),
            SourceError.Unavailable => string.Create(CultureInfo.InvariantCulture, $"{who} asked to come back later ({code})"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{who} answered {code}"),
        });
    }

    /// <summary>The bytes of an answer; null when it is larger than allowed.</summary>
    private static async Task<byte[]?> BodyAsync(HttpResponseMessage answer, int maxBytes, CancellationToken ct)
    {
        if (answer.Content.Headers.ContentLength > maxBytes)
        {
            return null;
        }

        await using var stream = await answer.Content.ReadAsStreamAsync(ct);
        using var kept = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (kept.Length + read > maxBytes)
            {
                return null;
            }

            kept.Write(buffer, 0, read);
        }

        return kept.ToArray();
    }
}

/// <summary>What a source answered: its status, its bytes when it is a 200 of an accepted size, and when
/// it answered.</summary>
public sealed record HttpAnswer(HttpStatusCode Status, byte[]? Bytes, DateTimeOffset TakenAt);
