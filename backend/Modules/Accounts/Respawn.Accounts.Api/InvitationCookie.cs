using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Respawn.Accounts.Api;

/// <summary>An invitation's token, kept by the browser between the page its link opens and the start of a
/// sign-in through a provider: that start is a navigation, whose address a token must not be in (it would
/// be in the history and in a reverse proxy's log). HttpOnly, read only by the start of that sign-in, for a
/// few minutes, and taken away by the first start that takes it to a provider.
///
/// Over HTTPS it is this host's alone, like the session's and the sign-in's own cookies: another service
/// on a neighbouring subdomain could otherwise plant one, and have the invitee's new account use the
/// invitation it chose, or none. The prefix wants Secure and the whole site as its path; only the start
/// reads it all the same. Over plain HTTP, on localhost, it keeps the routes of that start as its path.</summary>
internal static class InvitationCookie
{
    private const string BaseName = "respawn_invitation";

    /// <summary>The routes that start a sign-in through a provider: the path without the prefix.</summary>
    private const string StartPath = "/api/v1/auth/oidc";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public static void Set(HttpContext http, string token)
    {
        var session = Session(http);
        http.Response.Cookies.Append(session.Prefixed(BaseName), token, new CookieOptions
        {
            MaxAge = Lifetime,
            HttpOnly = true,
            Secure = session.Secure,
            SameSite = SameSiteMode.Lax,
            Path = PathOf(session),
        });
    }

    /// <summary>The token the request carries, if it may be one. The cookie stays until
    /// <see cref="Forget"/>.</summary>
    public static string? Read(HttpContext http) =>
        http.Request.Cookies[Session(http).Prefixed(BaseName)] is { Length: > 0 and <= InvitationRequest.TokenMaxLength } token
            ? token
            : null;

    /// <summary>Takes the cookie away: its token is on its way to the provider, in the sign-in's state.</summary>
    public static void Forget(HttpContext http)
    {
        var session = Session(http);
        http.Response.Cookies.Delete(session.Prefixed(BaseName), new CookieOptions { Path = PathOf(session), Secure = session.Secure });
    }

    private static string PathOf(SessionCookieOptions session) => session.Secure ? "/" : StartPath;

    private static SessionCookieOptions Session(HttpContext http) => http.RequestServices.GetRequiredService<SessionCookieOptions>();
}
