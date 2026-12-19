using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.OpenApi;
using Respawn.Accounts.Api;
using Respawn.Games.Api;
using Respawn.Host.Configuration;
using Respawn.Host.Errors;
using Respawn.Host.Http;
using Respawn.Host.Modules;
using Respawn.Persistence;
using Respawn.SharedKernel;

// The host: /healthz, the front, the HTTP pipeline, the database, and the modules that
// provide the public API under /api/v1. Composition only: no business rule lives here.

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(console =>
{
    console.SingleLine = true;
    console.UseUtcTimestamp = true;
    console.TimestampFormat = "yyyy-MM-ddTHH:mm:ssZ ";
});
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    // No route takes more than a few hundred bytes, so a larger body is refused before it is read
    // rather than after. A provider's and Steam's answers come back in the address, not in a body.
    kestrel.Limits.MaxRequestBodySize = 64 * 1024;
});

var services = builder.Services;

// Settings are built from the configuration once the host is, so a test host can supply its own, and
// all of them before the app starts: one that cannot be read stops the start (SettingsCheck).
services.AddSingleton(provider => RespawnSettings.Http(provider.GetRequiredService<IConfiguration>()));
services.AddSingleton<SettingsCheck>();
services.TryAddSingleton(TimeProvider.System);

// The one database, connected to and every module migrated in the background from the start, which
// never waits for it.
services.AddDatabase(provider => RespawnSettings.Database(provider.GetRequiredService<IConfiguration>()));
services.AddHostedService<DatabaseStart>();

// The modules. AddAuthentication, which Accounts calls, brings ASP.NET Core Data Protection along,
// for the state another site hands back during a navigation; its keys stay in memory (KeysInMemory).
services.AddAccounts();
services.AddGames();
services.AddDataProtectionInMemory();

services
    .AddControllers(mvc =>
        // Validation errors name the fields as the API spells them.
        mvc.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider(JsonNamingPolicy.SnakeCaseLower)))
    .AddJsonOptions(json => json.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower)
    .ConfigureApiBehaviorOptions(api =>
    {
        api.InvalidModelStateResponseFactory = ApiErrors.InvalidRequest;
        api.SuppressMapClientErrors = true; // no ProblemDetails: the one error format is ours
    });
// The description is built from these options, not from the controllers': without them it would spell
// the fields in camelCase while the API answers in snake_case, and call every number "a number or a
// string" (the web defaults also read a number written as text), which the front's types would repeat.
services.ConfigureHttpJsonOptions(json =>
{
    json.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    json.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
services.AddOpenApi(openApi =>
{
    openApi.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "respawn";
        document.Info.Version = Environment.GetEnvironmentVariable("APP_VERSION") ?? "dev";
        // The address the description was asked at is not part of the contract: without it the document
        // is the same wherever the app runs, so the copy the front's types are generated from can be compared.
        document.Servers?.Clear();
        return Task.CompletedTask;
    });
    // A field that takes a closed set of words says them, so the front's types list them rather than
    // any string: a request checks them, an answer marks them for the description alone.
    openApi.AddSchemaTransformer((schema, context, _) =>
    {
        if (context.JsonPropertyInfo?.AttributeProvider?.GetCustomAttributes(typeof(AllowedValuesAttribute), inherit: true)
            is [AllowedValuesAttribute allowed, ..])
        {
            var words = allowed.Values.OfType<string>().Select(word => (JsonNode)JsonValue.Create(word));
            // An enum without null would refuse the null that a field which may be null holds.
            schema.Enum = [.. schema.Type?.HasFlag(JsonSchemaType.Null) == true ? words.Append(null!) : words];
        }

        return Task.CompletedTask;
    });
    // The same for a query parameter repeated for several words: its items say them.
    openApi.AddOperationTransformer((operation, context, _) =>
    {
        foreach (var parameter in operation.Parameters ?? [])
        {
            var described = context.Description.ParameterDescriptions.FirstOrDefault(said => said.Name == parameter.Name);
            if ((described?.ModelMetadata as DefaultModelMetadata)?.Attributes.ParameterAttributes?.OfType<EachOfAttribute>().FirstOrDefault()
                    is { } each
                && parameter.Schema?.Items is OpenApiSchema items)
            {
                items.Enum = [.. each.Words.Select(word => (JsonNode)JsonValue.Create(word))];
            }
        }

        return Task.CompletedTask;
    });
});
services.AddExceptionHandler<ApiExceptionHandler>();

// Each module names its rate-limit policies; the answer to a request over the limit is the host's.
services.AddRateLimiter(_ => { });
// A navigation is the exception: an error would be a page of JSON in the visitor's browser, so it goes
// back to the app with its outcome.
services.AddOptions<RateLimiterOptions>().Configure(limiter =>
    limiter.OnRejected = (rejected, _) =>
    {
        var http = rejected.HttpContext;
        if (http.GetEndpoint()?.Metadata.GetMetadata<NavigationAttribute>() is { } navigation)
        {
            // As every navigation goes back: an address of the app (Navigation.Back), which LocalRedirect
            // checks once more, in an answer no cache keeps.
            http.Response.Headers.CacheControl = "no-store";
            return new ValueTask(Results.LocalRedirect(Navigation.Back(
                http.Request.Query[Navigation.ReturnParameter], navigation.OutcomeParameter, Navigation.Failed))
                .ExecuteAsync(http));
        }

        if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return new ValueTask(ApiErrors.WriteAsync(http, HostErrors.TooManyRequests));
    });
services.AddOptions<ForwardedHeadersOptions>().Configure<HttpSettings>((forwarded, http) =>
{
    forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
    forwarded.ForwardLimit = null; // walk the header from the right, past every listed proxy
    forwarded.KnownProxies.Clear();
    forwarded.KnownIPNetworks.Clear();
    foreach (var network in http.TrustedProxies)
    {
        forwarded.KnownIPNetworks.Add(network);
    }
});

var app = builder.Build();

// A setting that cannot be read, settings that let nobody sign in, or a data directory that cannot be
// written: SettingsCheck said which. A plain exit before anything starts, not a crash on top of it.
if (!app.Services.GetRequiredService<SettingsCheck>().Passes())
{
    // Disposed, the console writes out the line that says why before the process ends.
    await app.DisposeAsync();
    return 1;
}

app.UseMiddleware<ProxyWarningMiddleware>();
app.UseForwardedHeaders();
app.UseMiddleware<PublicAddressMiddleware>((IReadOnlyList<string>)[GamesApi.SteamLinkPath, AccountsApi.ProviderSignInPath]);
app.UseMiddleware<SiteGuardMiddleware>();
app.UseExceptionHandler(_ => { });
// A status without a body (an unknown route, a method that is not allowed) still answers in the one
// error format. Kept by nobody: a file's own "keep it for a year" is already set when the static files
// refuse a range or a condition.
app.UseStatusCodePages(context =>
{
    var response = context.HttpContext.Response;
    response.Headers.CacheControl = "no-store";
    return ApiErrors.WriteAsync(context.HttpContext, HostErrors.HttpError(response.StatusCode));
});
app.UseFront();
app.UseRouting();
app.UseRateLimiter();
app.UseProviderSchemes();
app.UseAuthentication();
app.UseAuthorization();

// Answers without the database or any secret: it says the process is up, nothing more.
app.MapGet("/healthz", () => Results.Json(new { status = "ok" })).ExcludeFromDescription();
// Answers once the database is connected to and its schemas migrated, and while it still answers; 503
// database_unavailable otherwise: what a load balancer or an orchestrator waits for before sending
// visitors. Asking starts an attempt when none is under way.
app.MapGet("/readyz", async (IConnectionSource database, CancellationToken ct) =>
{
    await database.CheckAsync(ct);
    return Results.Json(new { status = "ready" });
}).ExcludeFromDescription();
app.MapOpenApi("/api/v1/openapi.json");
// A route of the API asks for a session unless it says otherwise: one open to all says so with
// [AllowAnonymous], so a route written without a word about who may call it is not public.
app.MapControllers().RequireAuthorization();

app.Run();

return 0;
