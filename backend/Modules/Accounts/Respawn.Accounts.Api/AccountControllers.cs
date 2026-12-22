using System.ComponentModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Respawn.Accounts.Ports;
using Respawn.SharedKernel;

namespace Respawn.Accounts.Api;

// The routes of the Accounts module in the public API, version 1.

[ApiController]
[Route("api/v1")]
[Produces("application/json")]
[AccountRefusals]
public sealed class ConfigController(IAccountService accounts) : ControllerBase
{
    [HttpGet("config")]
    [AllowAnonymous]
    [EndpointSummary("What the sign-in page may offer")]
    public async Task<ConfigResponse> Get(CancellationToken ct)
    {
        var options = await accounts.GetSignInOptionsAsync(ct);
        return new ConfigResponse(
            options.LocalSignIn,
            options.RegistrationOpen,
            options.FirstAccount,
            options.PasswordMinLength,
            [.. options.Providers.Select(p => new ProviderResponse(p.Name, p.Label))]);
    }
}

[ApiController]
[Route("api/v1/instance")]
[Produces("application/json")]
[AccountRefusals]
public sealed class InstanceController(IAccountService accounts, ILogger<InstanceController> logger) : ControllerBase
{
    [HttpPut("registration")]
    [Authorize(Policy = AccountsApi.Administrator)]
    [EndpointSummary("Open or close registration, as an administrator")]
    [EndpointDescription(
        "Open, anyone may create a local account or come in through a provider; closed, only the providers set "
        + "to create accounts still do. /api/v1/config says which it is. 403 forbidden: the signed-in account "
        + "is not an administrator.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> SetRegistration(RegistrationRequest body, CancellationToken ct)
    {
        var actor = HttpContext.Features.GetRequiredFeature<Account>();
        await accounts.SetRegistrationOpenAsync(actor, body.Open!.Value, ct);
        logger.LogInformation("registration {State} by the administrator {Account}", body.Open.Value ? "opened" : "closed", actor.Id);
        return NoContent();
    }

    [HttpPost("invitations")]
    [Authorize(Policy = AccountsApi.Administrator)]
    [EndpointSummary("Make an invitation, as an administrator")]
    [EndpointDescription(
        "One person may create an account with it while registration is closed, once, for 7 days: locally "
        + "(POST /api/v1/auth/register with invitation) or through a provider (POST /api/v1/invitations/hold, then its sign-in). "
        + "The token is told in this answer only, and kept as a digest. 403 forbidden: not an administrator.")]
    [ProducesResponseType<NewInvitationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateInvitation(CancellationToken ct)
    {
        var actor = HttpContext.Features.GetRequiredFeature<Account>();
        var made = await accounts.CreateInvitationAsync(actor, ct);
        logger.LogInformation("invitation {Invitation} made by the administrator {Account}", made.Invitation.Id, actor.Id);
        return StatusCode(
            StatusCodes.Status201Created,
            new NewInvitationResponse(made.Invitation.Id, made.Token, made.Invitation.CreatedAt, made.Invitation.ExpiresAt));
    }

    [HttpGet("invitations")]
    [Authorize(Policy = AccountsApi.Administrator)]
    [EndpointSummary("The invitations still to be used, as an administrator")]
    [EndpointDescription("The oldest first, without their tokens. 403 forbidden: not an administrator.")]
    [ProducesResponseType<IReadOnlyList<InvitationResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<InvitationResponse>> Invitations(CancellationToken ct) =>
        [.. (await accounts.GetInvitationsAsync(HttpContext.Features.GetRequiredFeature<Account>(), ct)).Select(InvitationResponse.From)];

    [HttpDelete("invitations/{id:guid}")]
    [Authorize(Policy = AccountsApi.Administrator)]
    [EndpointSummary("Take back an invitation nobody used, as an administrator")]
    [EndpointDescription("Its link then lets nobody in. 404 invitation_unknown: none such, or used already. 403 forbidden: not an administrator.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeInvitation(Guid id, CancellationToken ct)
    {
        var actor = HttpContext.Features.GetRequiredFeature<Account>();
        await accounts.RevokeInvitationAsync(actor, id, ct);
        logger.LogInformation("invitation {Invitation} taken back by the administrator {Account}", id, actor.Id);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1/invitations")]
[Produces("application/json")]
[AccountRefusals]
public sealed class InvitationsController(IAccountService accounts) : ControllerBase
{
    [HttpPost("check")]
    [AllowAnonymous]
    [EnableRateLimiting(AccountsApi.SignInRateLimit)]
    [EndpointSummary("Whether an invitation still lets someone in")]
    [EndpointDescription(
        "Asked by the page an invitation's link opens, before anyone signs up. The token goes in the body, never "
        + "in an address. 404 invitation_unknown, 409 invitation_used, 410 invitation_expired. Counted with the "
        + "sign-in routes' attempts.")]
    [ProducesResponseType<InvitationCheckResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status410Gone)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public async Task<InvitationCheckResponse> Check(InvitationRequest body, CancellationToken ct) =>
        new(await accounts.CheckInvitationAsync(body.Token, ct));

    [HttpPost("hold")]
    [AllowAnonymous]
    [EnableRateLimiting(AccountsApi.SignInRateLimit)]
    [EndpointSummary("Keep an invitation for the next sign-in through a provider")]
    [EndpointDescription(
        "Asked by the page an invitation's link opens, just before it sends the browser to "
        + "GET /api/v1/auth/oidc/{provider}: the token goes in the body, never in an address, and the browser "
        + "keeps it for a few minutes in an HttpOnly cookie that only that sign-in reads, then forgets. It is "
        + "checked when it is used, not here. Counted with the sign-in routes' attempts.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public IActionResult Hold(InvitationRequest body)
    {
        InvitationCookie.Set(HttpContext, body.Token);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
[AccountRefusals]
public sealed class AuthController(
    IAccountService accounts, AccountOptions options, SessionCookieOptions cookie, ILogger<AuthController> logger) : ControllerBase
{
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(AccountsApi.SignInRateLimit)]
    [EndpointSummary("Create a local account and sign in")]
    [EndpointDescription(
        "Where registration is open, or with the token of an invitation (invitation), which lets one account in "
        + "while it is closed and is used by it. 403 registration_closed; 409 account_exists; with an invitation "
        + "while registration is closed, 404 invitation_unknown, 409 invitation_used, 410 invitation_expired, and "
        + "nothing is created. Where registration is open, such an invitation changes nothing.")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status410Gone)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<UserResponse>> Register(RegisterRequest body, CancellationToken ct)
    {
        var signedIn = await accounts.RegisterAsync(body.Email, body.DisplayName, body.Password, body.Invitation, ct);
        return StatusCode(StatusCodes.Status201Created, await SignInAsync(signedIn));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(AccountsApi.SignInRateLimit)]
    [EndpointSummary("Sign in with a local account")]
    [EndpointDescription(
        "401 invalid_credentials: the e-mail or the password is wrong, or the account is locked for a while. "
        + "403 local_sign_in_disabled: the instance takes no local sign-in. Counted with the sign-in routes' attempts.")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public async Task<UserResponse> Login(LoginRequest body, CancellationToken ct) =>
        await SignInAsync(await accounts.LoginAsync(body.Email, body.Password, ct));

    [HttpPost("logout")]
    [AllowAnonymous]
    [EndpointSummary("Sign out of this browser")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await accounts.LogoutAsync(SessionCookie.Carried(HttpContext), ct);
        SessionCookie.Clear(Response, cookie);
        return NoContent();
    }

    private async Task<UserResponse> SignInAsync(SignedIn signedIn)
    {
        await SessionCookie.ReplaceAsync(HttpContext, accounts, signedIn.SessionToken, options, cookie, logger);
        return UserResponse.From(signedIn.Account);
    }
}

/// <summary>The sign-in and the link through a provider: navigations, not calls. Apart from
/// <see cref="AuthController"/> because starting one needs no database: a controller that took the
/// account service would answer an error, a page of JSON in the visitor's browser, while the database
/// is away.</summary>
[ApiController]
[Route("api/v1/auth")]
[Tags("Auth")]
public sealed class ProviderSignInController(AccountOptions options, ILogger<ProviderSignInController> logger) : ControllerBase
{
    [HttpGet("oidc/{provider}")]
    [AllowAnonymous]
    [EnableRateLimiting(AccountsApi.SignInRateLimit)]
    [EndpointSummary("Sign in through a configured provider: sends the browser to the provider")]
    [EndpointDescription(
        "A navigation from the app's own pages, not a call: the browser is sent to the provider, which sends it "
        + "back to the API once the visitor has signed in there. The API opens a session for the account the "
        + "provider's identity is linked to, or creates the account where registration allows it (or the provider "
        + "creates accounts, or an invitation held by POST /api/v1/invitations/hold lets it in), and the browser lands on return_to. It never links: a "
        + "session the browser already has is closed and replaced. Anything else lands on return_to with "
        + "provider_sign_in set to registration_closed, invitation_unknown, invitation_used, invitation_expired "
        + "(the invitation lets nobody in; nothing is created. Where registration is open or the provider creates "
        + "accounts, such an invitation changes nothing), link_provider_first (the provider's verified e-mail is an account's: sign in to "
        + "it, then link the provider), denied (the provider turned the visitor away), failed (nothing was "
        + "proven, or the sign-in was not started: the navigation did not come from the app's own pages, the "
        + "provider is not configured, or there were too many attempts) or unavailable (the provider could not "
        + "be asked; trying again may work). The answer is always a redirect, never an error.")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [Navigation(ProviderSignIn.OutcomeParameter)]
    public Task<IResult> SignInWithProvider(
        string provider,
        [FromQuery(Name = "return_to"), Description("The path of the app to come back to, at most 512 characters; the home when it is not one.")]
        string? returnTo = null) =>
        StartAsync(provider, returnTo, link: false);

    [HttpGet("oidc/{provider}/link")]
    [AllowAnonymous]
    [EnableRateLimiting(AccountsApi.SignInRateLimit)]
    [EndpointSummary("Link a configured provider to the signed-in account: sends the browser to the provider")]
    [EndpointDescription(
        "A navigation from the app's own pages, not a call, and only on purpose (the account menu): the browser "
        + "is sent to the provider, and the identity it proves is linked to the account signed in when the link "
        + "started, which must still be signed in when the browser comes back. The browser lands on return_to "
        + "with provider_sign_in set to linked, linked_elsewhere (the identity is linked to another account), "
        + "denied, failed (as for a sign-in, and when nobody is signed in) or unavailable. No session is "
        + "opened. The answer is always a redirect, never an error.")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [Navigation(ProviderSignIn.OutcomeParameter)]
    public Task<IResult> LinkProvider(
        string provider,
        [FromQuery(Name = "return_to"), Description("The path of the app to come back to, at most 512 characters; the home when it is not one.")]
        string? returnTo = null) =>
        StartAsync(provider, returnTo, link: true);

    /// <summary>Where the provider sends the browser back. The provider's handler answers there before any
    /// route does; this route says how many returns a client may make (a return costs a question to the
    /// provider and a line of the log, and anyone can write one), in a bucket apart from the sign-in
    /// routes', and answers the rare request the handler lets through. Not part of the contract: nothing but
    /// the provider's redirect comes here.</summary>
    [HttpGet("oidc/{provider}/callback")]
    [AllowAnonymous]
    [EnableRateLimiting(AccountsApi.ProviderReturnRateLimit)]
    [Navigation(ProviderSignIn.OutcomeParameter)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public IResult BackFromProvider(string provider) => Back(returnTo: null, Navigation.Failed);

    /// <summary>Sends the browser to the provider: a sign-in, or, with <paramref name="link"/>, a link to
    /// the account signed in. Which of the two is said by the route the visitor chose, never by a session
    /// the browser happens to carry: a session planted in it must not turn a sign-in into a link.
    ///
    /// A navigation: whatever stops it, the browser goes back to the app with a word it can show, never to
    /// an error, which the visitor would see as a page of JSON.</summary>
    private async Task<IResult> StartAsync(string provider, string? returnTo, bool link)
    {
        Response.Headers.CacheControl = "no-store";

        // Another site's page must not send a visitor to a provider in the app's name. The browser says
        // where a navigation comes from; one typed or bookmarked says "none". One that went through another
        // site on its way (a reverse proxy's own sign-in) is not sent on either: back in the app, the
        // visitor asks again, from its own page this time.
        if (Request.Headers["Sec-Fetch-Site"].ToString() is { Length: > 0 } from && !Navigation.OwnPage(from))
        {
            return Back(returnTo, Navigation.Failed);
        }

        // From here on, the provider as the settings name it, never the word of the address.
        if (options.OidcProviders.FirstOrDefault(each => each.Name == provider) is not { } configured)
        {
            return Back(returnTo, Navigation.Failed);
        }

        // An invitation held for a sign-in, read only by a sign-in that goes on to its provider, and
        // forgotten only once it is on its way there: a start that goes nowhere leaves it for the next.
        var invitation = link ? null : InvitationCookie.Read(HttpContext);
        var properties = new AuthenticationProperties { RedirectUri = Navigation.ReturnPath(returnTo) };
        if (invitation is not null)
        {
            // Carried in the protected state to the provider and back, like the link's owner: checked and
            // used only once the provider has proven someone with no account yet.
            properties.Items[ProviderSignIn.InvitationItem] = invitation;
        }

        if (link)
        {
            // The route asks for no session of the pipeline, whose refusal would be an error: it looks
            // the session up itself.
            Account? owner;
            try
            {
                // Resolved here, not injected: the account service comes with the database, which a
                // sign-in does not need to start.
                var accounts = HttpContext.RequestServices.GetRequiredService<IAccountService>();
                owner = await accounts.FindSignedInAsync(SessionCookie.Carried(HttpContext), HttpContext.RequestAborted);
            }
            catch (Exception ex) when (DatabaseUnavailableException.Among(ex))
            {
                logger.LogWarning("a link through {Provider} could not start: {Reason}", configured.Name, ex.Message);
                return Back(returnTo, ProviderSignIn.Unavailable);
            }

            if (owner is null)
            {
                return Back(returnTo, Navigation.Failed);
            }

            properties.Items[ProviderSignIn.LinkItem] = owner.Id.ToString();
        }

        try
        {
            // The provider's discovery document is read here, the first time and once a day after.
            await HttpContext.ChallengeAsync(ProviderSignIn.Scheme(configured.Name), properties);
            if (invitation is not null)
            {
                InvitationCookie.Forget(HttpContext);
            }
        }
        catch (Exception ex) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            // A navigation: the browser goes back to the app with a word it can show, not an error page,
            // whether the provider did not answer or answered something that is not a discovery document.
            var unavailable = Navigation.NotAnswering(ex);
            logger.LogWarning(
                "the provider {Provider} could not be asked to start a sign-in: {Reason}", configured.Name, ProviderSignIn.Cause(ex));
            return Back(returnTo, unavailable ? ProviderSignIn.Unavailable : Navigation.Failed);
        }

        return Results.Empty;
    }

    /// <summary>Back to the app with the navigation's outcome, the way every navigation goes back
    /// (<see cref="ProviderSignIn.GoBack"/>).</summary>
    private static IResult Back(string? returnTo, string outcome) =>
        ProviderSignIn.GoBack(Navigation.Back(returnTo, ProviderSignIn.OutcomeParameter, outcome));
}

[ApiController]
[Route("api/v1")]
[Produces("application/json")]
[AccountRefusals]
public sealed class MeController(IAccountService accounts) : ControllerBase
{
    [HttpGet("me")]
    [Authorize]
    [EndpointSummary("The signed-in account")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    public UserResponse Get() => UserResponse.From(SignedIn);

    [HttpGet("me/providers")]
    [Authorize]
    [EndpointSummary("The instance's providers, and which ones the signed-in account is linked to")]
    [EndpointDescription(
        "The providers of /config, in the same order, each with linked: true when an identity it proves already "
        + "signs in to this account. An empty list when the instance has none.")]
    [ProducesResponseType<IReadOnlyList<AccountProviderResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IReadOnlyList<AccountProviderResponse>> Providers(CancellationToken ct) =>
        [.. (await accounts.GetProvidersAsync(SignedIn.Id, ct))
            .Select(each => new AccountProviderResponse(each.Provider.Name, each.Provider.Label, each.Linked))];

    [HttpPut("me/settings")]
    [Authorize]
    [EndpointSummary("Keep the settings of the interface on the signed-in account")]
    [EndpointDescription(
        "The language, the theme and the character, the three together, in place of the ones the account had: "
        + "the front applies them after each sign-in, whatever the browser. The answer is the account as it now is. "
        + "422 invalid_request: a setting is missing or not one of its words.")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<UserResponse>> SaveSettings(SettingsRequest body, CancellationToken ct) =>
        await accounts.SaveSettingsAsync(SignedIn.Id, body.ToSettings(), ct) is { } account
            ? UserResponse.From(account)
            // The account went away during the request: its session goes with it.
            : AccountsApi.Error(AccountErrors.NotSignedIn);

    [HttpPut("me/display-name")]
    [Authorize]
    [EndpointSummary("Change the display name of the signed-in account")]
    [EndpointDescription(
        "The name the other members see the account by, in place of the one it had. Not unique: another account "
        + "may have the same. No session is closed. The answer is the account as it now is. 422 invalid_request: "
        + "the name has nothing to see, is too long, or holds a control character or one that changes the direction "
        + "of the text, as at registration.")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<UserResponse>> ChangeDisplayName(DisplayNameRequest body, CancellationToken ct) =>
        await accounts.SetDisplayNameAsync(SignedIn.Id, body.DisplayName, ct) is { } account
            ? UserResponse.From(account)
            // As for the settings: the account went away during the request.
            : AccountsApi.Error(AccountErrors.NotSignedIn);

    [HttpDelete("me/other-sessions")]
    [Authorize]
    [EndpointSummary("Sign out everywhere else")]
    [EndpointDescription(
        "Closes every session of the signed-in account but the one making the request, which stays open: "
        + "every other browser is signed out at its next request. Every API token of the account is revoked too. "
        + "The answer says how many sessions were closed.")]
    [ProducesResponseType<SessionsClosedResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SessionsClosedResponse>> SignOutElsewhere(CancellationToken ct) =>
        SessionCookie.Carried(HttpContext) is { Length: > 0 } token
            ? new SessionsClosedResponse(await accounts.SignOutElsewhereAsync(SignedIn, token, ct))
            : AccountsApi.Error(AccountErrors.NotSignedIn);

    [HttpPut("me/password")]
    [Authorize]
    [EnableRateLimiting(AccountsApi.SignInRateLimit)]
    [EndpointSummary("Change the password of the signed-in account")]
    [EndpointDescription(
        "The current password is proven as at a sign-in: 401 invalid_credentials when it is wrong or the account "
        + "is locked for a while, and a wrong one counts toward that lock. The new one then replaces it, and every "
        + "other session of the account is closed and every API token revoked; the one making the request stays "
        + "open. 409 no_password: the "
        + "account signs in through a provider only. 422 weak_password: the new one is shorter than the instance asks. "
        + "Counted with the sign-in routes' attempts. Still allowed while the instance has local sign-in turned off.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ChangePassword(PasswordRequest body, CancellationToken ct)
    {
        if (SessionCookie.Carried(HttpContext) is not { Length: > 0 } token)
        {
            return AccountsApi.Error(AccountErrors.NotSignedIn);
        }

        await accounts.ChangePasswordAsync(SignedIn, token, body.CurrentPassword, body.NewPassword, ct);
        return NoContent();
    }

    private Account SignedIn => HttpContext.Features.GetRequiredFeature<Account>();
}

[ApiController]
[Route("api/v1/me/tokens")]
[Produces("application/json")]
[AccountRefusals]
[SessionOnly]
public sealed class ApiTokensController(IApiTokenService tokens) : ControllerBase
{
    [HttpGet]
    [Authorize]
    [EndpointSummary("The signed-in account's tokens of the public API")]
    [EndpointDescription(
        "The tokens that still work, the last made first, each with its name, how it ends, when it was made, when "
        + "it expires and when it was last used; never their secrets. An expired token is not listed. A session "
        + "only: a token is answered 403 read_only_token here.")]
    [ProducesResponseType<ApiTokensResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ApiTokensResponse> List(CancellationToken ct) =>
        new([.. (await tokens.ListAsync(SignedIn, ct)).Select(ApiTokenResponse.From)]);

    [HttpPost]
    [Authorize]
    [EndpointSummary("Make a token of the public API")]
    [EndpointDescription(
        "A token reads for the signed-in account: sent as Authorization: Bearer, it is answered on the routes that "
        + "only read (GET), never as an administrator; any other route answers it 403 read_only_token. It lasts "
        + "expires_in_days (30, 90 or 365), or until revoked when absent or null. The answer holds its secret, "
        + "told this once: the instance keeps only its hash. 409 too_many_tokens: the account has 20 already. 422 "
        + "invalid_request: the name has nothing to see, is too long or holds a control character, or the "
        + "lifetime is not one of those offered.")]
    [ProducesResponseType<NewApiTokenResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<NewApiTokenResponse>> Create(ApiTokenRequest body, CancellationToken ct)
    {
        var made = await tokens.CreateAsync(SignedIn, body.Name, body.ExpiresInDays, ct);
        return StatusCode(StatusCodes.Status201Created, new NewApiTokenResponse(ApiTokenResponse.From(made.Token), made.Secret));
    }

    [HttpDelete("{id:guid}")]
    [Authorize]
    [EndpointSummary("Revoke a token of the public API")]
    [EndpointDescription(
        "The token stops working at once: its next request is answered 401. 404 unknown_token: the account has no "
        + "token of that id, never made, revoked already, or expired.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        await tokens.RevokeAsync(SignedIn, id, ct);
        return NoContent();
    }

    private Account SignedIn => HttpContext.Features.GetRequiredFeature<Account>();
}

[ApiController]
[Route("api/v1/me/shares")]
[Produces("application/json")]
public sealed class SharesController(ISharingService sharing) : ControllerBase
{
    [HttpGet]
    [Authorize]
    [EndpointSummary("What the signed-in account shares, and with whom")]
    [EndpointDescription(
        "The three scopes, library, opinions and activity, each private until shared: shared with the group "
        + "since a moment, or not. The group is the instance's default one, every account's, with its other "
        + "members' display names. ask_to_share is set while the account shares no library and someone joined "
        + "since it joined or last answered.")]
    [ProducesResponseType<SharesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<SharesResponse> Get(CancellationToken ct) =>
        SharesResponse.From(await sharing.GetAsync(SignedIn.Id, ct));

    [HttpPut("{scope}")]
    [Authorize]
    [EndpointSummary("Share a scope with the group")]
    [EndpointDescription(
        "library, opinions or activity: the group sees it from the next request on. Sharing it again keeps "
        + "when it started. The answer is what the account shares now. 404 unknown_scope: not one of the three.")]
    [ProducesResponseType<SharesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SharesResponse>> Share(string scope, CancellationToken ct) =>
        ShareWords.Parse(scope) is { } known
            ? SharesResponse.From(await sharing.ShareAsync(SignedIn.Id, known, ct))
            : AccountsApi.Error(AccountErrors.UnknownScope);

    [HttpDelete("{scope}")]
    [Authorize]
    [EndpointSummary("Make a scope private again")]
    [EndpointDescription(
        "The group sees none of it from the next request on; nothing to do when it was private. The answer is "
        + "what the account shares now. 404 unknown_scope: not one of the three.")]
    [ProducesResponseType<SharesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SharesResponse>> Unshare(string scope, CancellationToken ct) =>
        ShareWords.Parse(scope) is { } known
            ? SharesResponse.From(await sharing.UnshareAsync(SignedIn.Id, known, ct))
            : AccountsApi.Error(AccountErrors.UnknownScope);

    [HttpPost("prompt")]
    [Authorize]
    [EndpointSummary("Answer \"not now\" to sharing the library")]
    [EndpointDescription(
        "ask_to_share is then null until someone else joins the group. To answer yes, share the library "
        + "(PUT /api/v1/me/shares/library), which ends the question too. The answer is what the account shares now.")]
    [ProducesResponseType<SharesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<SharesResponse> AnswerPrompt(CancellationToken ct) =>
        SharesResponse.From(await sharing.AnswerPromptAsync(SignedIn.Id, ct));

    private Account SignedIn => HttpContext.Features.GetRequiredFeature<Account>();
}
