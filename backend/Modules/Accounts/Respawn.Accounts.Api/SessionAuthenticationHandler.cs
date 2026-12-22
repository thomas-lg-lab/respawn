using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Respawn.Accounts.Ports;
using Respawn.SharedKernel;

namespace Respawn.Accounts.Api;

/// <summary>
/// Who is asking, from the session cookie, or from a token of the public API in <c>Authorization: Bearer</c>,
/// and nothing else: a request header such as Remote-User never identifies anyone. A request that carries a token
/// is the token's, whatever cookie it also carries.
///
/// A token only reads (<see cref="ApiTokenRules"/>): it is let in as its account, without the administrator's role,
/// and <see cref="ReadsOnly"/> refuses it a route that writes or one marked <see cref="SessionOnlyAttribute"/>.
///
/// Only the routes that ask for a signed-in account look the session up: the others, /healthz and the
/// page among them, are answered without the database.
/// </summary>
internal sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Session";

    /// <summary>The claim a token's request carries, which a session's does not.</summary>
    private const string ByToken = "respawn:api_token";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Looked up for a route that asks for a session and no other: one open to all ([AllowAnonymous])
        // answers without it, and without the database it would cost.
        var route = Context.GetEndpoint()?.Metadata;
        if (route?.GetMetadata<IAuthorizeData>() is null || route.GetMetadata<IAllowAnonymous>() is not null)
        {
            return AuthenticateResult.NoResult();
        }

        var bearer = Bearer(Context.Request);
        var session = bearer is null ? SessionCookie.Carried(Context) : null;
        if (string.IsNullOrEmpty(bearer) && string.IsNullOrEmpty(session))
        {
            return AuthenticateResult.NoResult();
        }

        // Resolved here, not injected: the services come with the database context, and a request without a
        // session is answered without it.
        var account = bearer is not null
            ? await Context.RequestServices.GetRequiredService<IApiTokenService>().FindReaderAsync(bearer, Context.RequestAborted)
            : await Context.RequestServices.GetRequiredService<IAccountService>().FindSignedInAsync(session, Context.RequestAborted);
        if (account is null)
        {
            return AuthenticateResult.NoResult();
        }

        Context.Features.Set(account);
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, account.Id.ToString())], Scheme.Name);
        if (bearer is not null)
        {
            identity.AddClaim(new Claim(ByToken, "read"));
        }
        else if (account.IsAdmin)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, AccountsApi.Administrator));
        }

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    /// <summary>Whether a request may be answered as it is let in: by a session always; by a token, on a route
    /// that only reads (GET or HEAD) and is not marked <see cref="SessionOnlyAttribute"/>.</summary>
    internal static bool ReadsOnly(HttpContext http, ClaimsPrincipal user) =>
        !user.HasClaim(claim => claim.Type == ByToken) || TokenMayRead(http);

    private static bool TokenMayRead(HttpContext http) =>
        (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
        && http.GetEndpoint()?.Metadata.GetMetadata<SessionOnlyAttribute>() is null;

    /// <summary>The token of <c>Authorization: Bearer</c>; null without that header, empty when it names none.</summary>
    private static string? Bearer(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        return header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? header[scheme.Length..].Trim() : null;
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        WriteAsync(AccountErrors.NotSignedIn);

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        WriteAsync(Context.User.HasClaim(claim => claim.Type == ByToken) && !TokenMayRead(Context)
            ? AccountErrors.ReadOnlyToken
            : AccountErrors.Forbidden);

    private Task WriteAsync(ApiError error)
    {
        Response.StatusCode = error.Status;
        return Response.WriteAsJsonAsync(ErrorResponse.Of(error), Context.RequestAborted);
    }
}
