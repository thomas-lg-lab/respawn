using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Respawn.Accounts.Ports;
using Respawn.SharedKernel;

namespace Respawn.Accounts.Api;

/// <summary>
/// Signing in through an OpenID Connect provider, done by the API: the browser is sent to the provider
/// and comes back to the API, which opens the session. The front only navigates; no token of the
/// provider ever reaches it.
///
/// The exchange (the authorization request with PKCE, the state and the nonce, the redemption of the
/// code, the validation of the ID token against the provider's published keys) is the work of ASP.NET
/// Core's OpenID Connect handler; what is written here is what the app does with someone a provider has
/// proven. The instance is a public client of each provider: no client secret.
///
/// Each configured provider is an authentication scheme of its own, added when its routes are first
/// asked for (<see cref="ProviderSignInPipeline.UseProviderSchemes"/>), since the providers are read from
/// the settings when first needed, not at start-up. The state is protected with the keys of ASP.NET
/// Core Data Protection, kept in memory: a sign-in started before a restart is started again.
/// </summary>
internal static class ProviderSignIn
{
    /// <summary>The parameter the front finds on the address it is sent back to, with the outcome.</summary>
    public const string OutcomeParameter = "provider_sign_in";

    /// <summary>The outcome when what was needed could not be asked (the provider, the database): trying
    /// again may work.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The account a link was started by, kept in the state the provider hands back.</summary>
    public const string LinkItem = "respawn.link";

    /// <summary>The item of the state that carries an invitation's token through a sign-in.</summary>
    public const string InvitationItem = "respawn.invitation";

    /// <summary>The HTTP client the handler asks the providers with: their discovery document, their keys,
    /// and the redemption of a code.</summary>
    public const string HttpClientName = "oidc";

    private const string SchemePrefix = "oidc-";

    /// <summary>The signatures an ID token may carry: asymmetric only, so no key of the provider is
    /// ever a shared secret.</summary>
    private static readonly string[] Algorithms =
    [
        SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
        SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSsaPssSha384, SecurityAlgorithms.RsaSsaPssSha512,
        SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512,
    ];

    public static string Scheme(string provider) => SchemePrefix + provider;

    /// <summary>Where the browser is sent to the provider.</summary>
    public static string StartPath(string provider) => $"{AccountsApi.ProviderSignInPath}/{provider}";

    /// <summary>Where the provider sends the browser back.</summary>
    public static string CallbackPath(string provider) => StartPath(provider) + "/callback";

    public static OidcProvider? Find(AccountOptions options, string? scheme) =>
        scheme is not null && scheme.StartsWith(SchemePrefix, StringComparison.Ordinal)
            ? options.OidcProviders.FirstOrDefault(provider => provider.Name == scheme[SchemePrefix.Length..])
            : null;

    public static void Configure(OpenIdConnectOptions oidc, OidcProvider provider, SessionCookieOptions session, HttpClient backchannel)
    {
        oidc.Authority = provider.Issuer;
        oidc.ClientId = provider.ClientId;
        oidc.ClientSecret = null;
        oidc.Backchannel = backchannel;
        oidc.DisableTelemetry = true;

        // The authorization code flow with PKCE, answered in the address of a plain navigation: a Lax
        // cookie follows it, where a form posted from the provider's site would carry none.
        oidc.ResponseType = OpenIdConnectResponseType.Code;
        oidc.ResponseMode = OpenIdConnectResponseMode.Query;
        oidc.UsePkce = true;
        oidc.Scope.Clear();
        oidc.Scope.Add(OpenIdConnectScope.OpenId);
        oidc.Scope.Add(OpenIdConnectScope.Email);
        oidc.Scope.Add("profile");

        // The ID token says who it is; nothing else is asked of the provider, and nothing of it is kept.
        oidc.SaveTokens = false;
        oidc.GetClaimsFromUserInfoEndpoint = false;
        oidc.MapInboundClaims = false;
        // The handler also accepts the issuer the discovery document names, which a provider gives as its
        // own; whichever was used, the identity is kept under the configured issuer (Identity below).
        oidc.TokenValidationParameters.ValidIssuers = [provider.Issuer, provider.Issuer + "/"];
        oidc.TokenValidationParameters.ValidAlgorithms = Algorithms;
        oidc.TokenValidationParameters.ClockSkew = TimeSpan.FromMinutes(1);

        oidc.CallbackPath = CallbackPath(provider.Name);
        // The provider's own sign-out never reaches this app: its session is the app's, not the provider's.
        oidc.SignedOutCallbackPath = PathString.Empty;
        oidc.RemoteSignOutPath = PathString.Empty;

        // How long a visitor has at the provider, which is also how long the address they come back by
        // stays good in their browser.
        oidc.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(10);
        // The cookies that tie the provider's answer to the browser that asked: Lax, which the navigation
        // back follows. Over HTTPS they are this host's alone, like the session's: another service on a
        // neighbouring subdomain could otherwise plant the pair of a sign-in it started, and send a
        // visitor to its end, signed in to an account that is not theirs. The prefix wants Secure and
        // the whole site as its path. On localhost, for HTTPS only when the app is reached over it.
        foreach (var cookie in new[] { oidc.CorrelationCookie, oidc.NonceCookie })
        {
            cookie.SameSite = SameSiteMode.Lax;
            cookie.SecurePolicy = session.Secure ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            if (session.Secure)
            {
                cookie.Name = session.Prefixed(cookie.Name!);
                cookie.Path = "/";
            }
        }

        oidc.Events = new OpenIdConnectEvents
        {
            OnTokenValidated = RequireSignature,
            OnTicketReceived = OnProvenAsync,
            OnAccessDenied = OnDenied,
            OnRemoteFailure = OnFailure,
        };
    }

    /// <summary>An ID token that carries no signature proves nobody. The handler lets one through when it
    /// comes from the token endpoint, as the specification allows (the connection to the provider stands
    /// for the signature); this app wants the signature too, by one of <see cref="Algorithms"/>. Checking
    /// the signature itself stays the handler's work: this only refuses a token that has none to check.</summary>
    private static Task RequireSignature(TokenValidatedContext context)
    {
        if (context.SecurityToken is not { RawSignature.Length: > 0 } token || !Algorithms.Contains(token.SignatureAlgorithm))
        {
            context.Fail("the ID token is not signed");
        }

        return Task.CompletedTask;
    }

    /// <summary>The provider has proven someone: a session for their account, or their identity linked
    /// to the account that asked. The browser then goes back to the app.</summary>
    private static async Task OnProvenAsync(TicketReceivedContext context)
    {
        var http = context.HttpContext;
        string? outcome;
        try
        {
            outcome = await CompleteAsync(context);
        }
        catch (AccountException refusal)
        {
            Log(http).LogInformation("a sign-in through {Scheme} was refused: {Reason}", context.Scheme.Name, refusal.Error);
            outcome = refusal.Error switch
            {
                AccountError.RegistrationClosed => "registration_closed",
                AccountError.InvitationUnknown => "invitation_unknown",
                AccountError.InvitationUsed => "invitation_used",
                AccountError.InvitationExpired => "invitation_expired",
                AccountError.LinkProviderFirst => "link_provider_first",
                AccountError.ProviderLinkedElsewhere => "linked_elsewhere",
                _ => "failed",
            };
        }
        catch (Exception ex) when (DatabaseUnavailableException.Among(ex))
        {
            // The browser is in the middle of a navigation: it goes back to the app, and may try again.
            Log(http).LogWarning("a sign-in through {Scheme} could not be recorded: {Reason}", context.Scheme.Name, ex.Message);
            outcome = Unavailable;
        }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
        {
            // Whatever happened here, the browser goes back to the app, and the log says what.
            Log(http).LogError(ex, "a sign-in through {Scheme} could not be recorded", context.Scheme.Name);
            outcome = "failed";
        }

        await GoBack(outcome is null
            ? Navigation.ReturnPath(context.ReturnUri)
            : Navigation.Back(context.ReturnUri, OutcomeParameter, outcome)).ExecuteAsync(http);
        context.HandleResponse();
    }

    /// <summary>A new session, or <c>linked</c>, or a refusal of the account rules (thrown).</summary>
    private static async Task<string?> CompleteAsync(TicketReceivedContext context)
    {
        var http = context.HttpContext;
        var options = http.RequestServices.GetRequiredService<AccountOptions>();
        var accounts = http.RequestServices.GetRequiredService<IAccountService>();
        var provider = Find(options, context.Scheme.Name);
        var subject = context.Principal?.FindFirstValue("sub");
        if (provider is null || string.IsNullOrEmpty(subject))
        {
            Log(http).LogInformation("a sign-in through {Scheme} proved nobody", context.Scheme.Name);
            return "failed";
        }

        var identity = Identity(provider, subject, context.Principal!);
        string? asked = null;
        context.Properties?.Items.TryGetValue(LinkItem, out asked);
        if (asked is not null)
        {
            // The account that started the link is the one that comes back: the state names it, and
            // the session must still be that account's.
            var signedIn = await accounts.FindSignedInAsync(SessionCookie.Carried(http), http.RequestAborted);
            if (!Guid.TryParse(asked, out var owner) || signedIn?.Id != owner)
            {
                Log(http).LogInformation("a link through {Scheme} came back to another session than the one that asked", context.Scheme.Name);
                return "failed";
            }

            await accounts.LinkProviderAsync(owner, identity, http.RequestAborted);
            return "linked";
        }

        string? invitation = null;
        context.Properties?.Items.TryGetValue(InvitationItem, out invitation);
        var session = await accounts.SignInWithProviderAsync(provider, identity, invitation, http.RequestAborted);
        await SessionCookie.ReplaceAsync(
            http, accounts, session.SessionToken, options, http.RequestServices.GetRequiredService<SessionCookieOptions>(), Log(http));
        return null;
    }

    /// <summary>Who the ID token says it is. The issuer is the configured one, whichever of its two
    /// spellings the token used.</summary>
    private static ExternalIdentity Identity(OidcProvider provider, string subject, ClaimsPrincipal principal)
    {
        static string? Claim(ClaimsPrincipal principal, string type) =>
            principal.FindFirstValue(type) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

        // A JSON boolean, which some providers send as a string.
        var verified = string.Equals(Claim(principal, "email_verified"), "true", StringComparison.OrdinalIgnoreCase);
        return new ExternalIdentity(
            Issuer: provider.Issuer,
            Subject: subject,
            Email: Claim(principal, "email")?.ToLowerInvariant(),
            EmailVerified: verified,
            Names: [.. new[] { Claim(principal, "name"), Claim(principal, "preferred_username") }.OfType<string>()]);
    }

    /// <summary>The provider turned the visitor away (its own policy, or the visitor said no).</summary>
    private static async Task OnDenied(AccessDeniedContext context)
    {
        Log(context.HttpContext).LogInformation("a sign-in through {Scheme} was denied by the provider", context.Scheme.Name);
        await GoBack(Navigation.Back(context.Properties?.RedirectUri, OutcomeParameter, "denied")).ExecuteAsync(context.HttpContext);
        context.HandleResponse();
    }

    /// <summary>Nothing was proven: the answer did not hold (the state, the nonce, the token), the visitor
    /// came back in another browser, or the provider could not be asked. The front is told which of the
    /// two it can act on: nothing was proven, or the provider did not answer and trying again may work.</summary>
    private static async Task OnFailure(RemoteFailureContext context)
    {
        var unavailable = Navigation.NotAnswering(context.Failure);
        if (unavailable)
        {
            Log(context.HttpContext).LogWarning(
                "the provider of {Scheme} could not be asked: {Reason}", context.Scheme.Name, Cause(context.Failure));
        }
        else
        {
            Log(context.HttpContext).LogInformation("a sign-in through {Scheme} did not complete: {Reason}", context.Scheme.Name, context.Failure?.Message);
        }

        // Where to go back to is in the state, which a failure that came before reading it leaves unread.
        var properties = context.Properties;
        if (properties is null
            && context.Options is OpenIdConnectOptions { StateDataFormat: { } format }
            && context.Request.Query["state"].ToString() is { Length: > 0 } state)
        {
            properties = format.Unprotect(state);
        }

        await GoBack(Navigation.Back(properties?.RedirectUri, OutcomeParameter, unavailable ? Unavailable : "failed")).ExecuteAsync(context.HttpContext);
        context.HandleResponse();
    }

    /// <summary>The one way back to the app at the end of a navigation, whatever its outcome: an address
    /// of the app (<see cref="Navigation.Back"/>), which the redirect checks once more, and an answer no
    /// cache keeps.</summary>
    internal static IResult GoBack(string address) => new WayBack(address);

    /// <summary>A redirect to an address of the app that no cache keeps.</summary>
    private sealed class WayBack(string address) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.LocalRedirect(address).ExecuteAsync(httpContext);
        }
    }

    /// <summary>What a provider that could not be asked comes down to, in one line: the first cause of the
    /// network's, and the one under it (a timeout, a refused connection). A provider away is a trouble to
    /// say, not a fault to trace.</summary>
    public static string Cause(Exception? failure)
    {
        var cause = failure;
        while (cause is not null and not (HttpRequestException or IOException or TimeoutException or OperationCanceledException))
        {
            cause = cause.InnerException;
        }

        cause ??= failure;
        return cause is null ? "unknown"
            : cause.InnerException is { } under ? $"{cause.Message} ({under.Message})"
            : cause.Message;
    }

    private static ILogger Log(HttpContext http) =>
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ProviderSignIn).FullName!);
}

/// <summary>The options of each provider's scheme, from the settings.</summary>
internal sealed class ProviderSchemeOptions(AccountOptions accounts, SessionCookieOptions session, IHttpClientFactory http)
    : IConfigureNamedOptions<OpenIdConnectOptions>
{
    public void Configure(OpenIdConnectOptions options)
    {
    }

    public void Configure(string? name, OpenIdConnectOptions options)
    {
        if (ProviderSignIn.Find(accounts, name) is { } provider)
        {
            ProviderSignIn.Configure(options, provider, session, http.CreateClient(ProviderSignIn.HttpClientName));
        }
    }
}

public static class ProviderSignInPipeline
{
    /// <summary>Adds a scheme for each configured provider when the routes of a sign-in through a provider
    /// are first asked for, so that the handler answers the provider's return. Placed by the host ahead of
    /// the authentication middleware.</summary>
    public static IApplicationBuilder UseProviderSchemes(this IApplicationBuilder app) =>
        app.Use(async (context, following) =>
        {
            if (context.Request.Path.StartsWithSegments(AccountsApi.ProviderSignInPath, StringComparison.OrdinalIgnoreCase))
            {
                // The provider sends the browser back by a plain navigation (response_mode=query). The handler
                // would take a posted form too, which nothing of this app sends: refused before it reads one.
                if (!HttpMethods.IsGet(context.Request.Method)
                    && context.Request.Path.Value!.EndsWith("/callback", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                    return;
                }

                var schemes = context.RequestServices.GetRequiredService<IAuthenticationSchemeProvider>();
                foreach (var provider in context.RequestServices.GetRequiredService<AccountOptions>().OidcProviders)
                {
                    var name = ProviderSignIn.Scheme(provider.Name);
                    if (await schemes.GetSchemeAsync(name) is null)
                    {
                        schemes.TryAddScheme(new AuthenticationScheme(name, provider.Label, typeof(OpenIdConnectHandler)));
                    }
                }
            }

            await following(context);
        });
}

/// <summary>A provider answering a server error has not answered: the sign-in may work when tried again. The
/// handler would otherwise take a 5xx of the token endpoint for a refusal of the code.</summary>
internal sealed class ProviderServerErrors : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if ((int)response.StatusCode < 500)
        {
            return response;
        }

        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException($"the provider answered {(int)status}", null, status);
    }
}
