using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Respawn.Persistence;
using Respawn.SharedKernel;

namespace Respawn.Host.Errors;

/// <summary>Every refusal the pipeline itself answers, declared once (the README's table of codes is checked
/// against them, and against the modules' own).</summary>
internal static class HostErrors
{
    public static readonly ApiError InvalidRequest = new(422, "invalid_request", "Check the request's fields.");
    public static readonly ApiError CrossSiteRequest = new(403, "cross_site_request", "This request comes from another site.");
    public static readonly ApiError TooManyRequests = new(429, "too_many_requests", "Too many attempts. Wait a moment and try again.");
    public static readonly ApiError DatabaseUnavailable = new(503, "database_unavailable", "The database is not available yet.");
    public static readonly ApiError InternalError = new(500, "internal_error", "Something went wrong on the server.");

    /// <summary>A status answered without a body of its own, by the framework rather than by a route: an unknown
    /// route (404), a method the route does not allow (405), a body of a type it does not read (415), a request the
    /// server could not read (400, 408, 413), a condition or a range a file does not meet (412, 416).
    /// A claim, not derived from the framework: <see cref="HttpError"/> takes any status, and one the framework
    /// starts answering must be added here and to the README.</summary>
    public static readonly IReadOnlyList<ApiError> HttpErrors =
        [.. new[] { 400, 404, 405, 408, 412, 413, 415, 416 }.Select(HttpError)];

    /// <summary>The refusal of a status answered without a body of its own.</summary>
    public static ApiError HttpError(int status) => new(status, "http_error", ReasonPhrases.GetReasonPhrase(status));
}

/// <summary>The errors the pipeline itself answers, in the API's one format.</summary>
internal static class ApiErrors
{
    public static Task WriteAsync(HttpContext context, ApiError error)
    {
        context.Response.StatusCode = error.Status;
        return context.Response.WriteAsJsonAsync(ErrorResponse.Of(error), context.RequestAborted);
    }

    /// <summary>A request that does not have the shape the route expects.</summary>
    public static IActionResult InvalidRequest(ActionContext context)
    {
        var fields = context.ModelState
            .Where(entry => entry.Value is { Errors.Count: > 0 })
            .Select(entry => entry.Key is "" or "$" ? "body" : entry.Key.TrimStart('$', '.'))
            .Distinct()
            .Order(StringComparer.Ordinal);
        var error = HostErrors.InvalidRequest.Saying($"Check these fields: {string.Join(", ", fields)}.");
        return new ObjectResult(ErrorResponse.Of(error)) { StatusCode = error.Status };
    }
}

/// <summary>What no module answered: the database not being there is a 503 the caller can retry;
/// anything else is a 500 that says nothing of what went wrong, the log does. A request its client
/// gave up is neither: nobody is there to answer, and nothing went wrong. Nor is a request the server
/// could not read (a body too large, too slow, or cut short): the client's mistake, answered with
/// its own status, and not an error of the app to log.</summary>
internal sealed class ApiExceptionHandler(IConnectionSource database, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>How long a client waits before it asks again while the database's schemas are being
    /// migrated.</summary>
    public const string RetryAfterSeconds = "2";

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
        {
            return true;
        }

        if (exception is BadHttpRequestException badRequest)
        {
            await ApiErrors.WriteAsync(context, HostErrors.HttpError(badRequest.StatusCode));
            return true;
        }

        if (DatabaseFailures.MeanUnavailable(exception))
        {
            // The database refused by the app itself already knows; one that failed in use may be lost.
            if (!DatabaseUnavailableException.Among(exception))
            {
                database.Lost(exception);
            }

            // The database's schemas are being migrated: it is most likely ready in a moment, and the
            // front asks again when it is told when.
            if (DatabaseUnavailableException.OnlyBusy(exception))
            {
                context.Response.Headers.RetryAfter = RetryAfterSeconds;
            }

            await ApiErrors.WriteAsync(context, HostErrors.DatabaseUnavailable);
            return true;
        }

        // What answered, as the app names it, and never the request's own words: a path or a method
        // the client wrote could forge lines of the log.
        logger.LogError(exception, "unhandled error in {Endpoint}", context.GetEndpoint()?.DisplayName ?? "no endpoint");
        await ApiErrors.WriteAsync(context, HostErrors.InternalError);
        return true;
    }
}
