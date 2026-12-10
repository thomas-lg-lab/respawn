using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Respawn.Accounts.Api;

/// <summary>An invitation's token, kept by the browser between the page its link opens and the start of a
/// sign-in through a provider: that start is a navigation, whose address a token must not be in (it would
/// be in the history and in a reverse proxy's log). HttpOnly, read only by the routes of that start, for a
/// few minutes, and taken away by the first start that takes it to a provider.</summary>
internal static class InvitationCookie
{
    private const string Name = "respawn_invitation";

    /// <summary>The routes that start a sign-in through a provider, and nothing else.</summary>
    private const string Path = "/api/v1/auth/oidc";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public static void Set(HttpContext http, string token) =>
        http.Response.Cookies.Append(Name, token, new CookieOptions
        {
            MaxAge = Lifetime,
            HttpOnly = true,
            Secure = Secure(http),
            SameSite = SameSiteMode.Lax,
            Path = Path,
        });

    /// <summary>The token the request carries, if it may be one. The cookie stays until
    /// <see cref="Forget"/>.</summary>
    public static string? Read(HttpContext http) =>
        http.Request.Cookies[Name] is { Length: > 0 and <= InvitationRequest.TokenMaxLength } token ? token : null;

    /// <summary>Takes the cookie away: its token is on its way to the provider, in the sign-in's state.</summary>
    public static void Forget(HttpContext http) =>
        http.Response.Cookies.Delete(Name, new CookieOptions { Path = Path, Secure = Secure(http) });

    private static bool Secure(HttpContext http) => http.RequestServices.GetRequiredService<SessionCookieOptions>().Secure;
}
