using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Respawn.Accounts.Api;
using Respawn.Testing;

namespace Respawn.Accounts.Tests.Support;

/// <summary>
/// An OpenID Connect provider answering from memory: discovery, keys, the authorization step and the
/// token endpoint.
///
/// The app's handler talks to it as to a real provider: the tokens are really signed and the keys really
/// published, the code is redeemed with its PKCE verifier, and the ID token carries the nonce the app
/// asked for, so every check of the exchange is exercised; only the network is replaced. The visitor's
/// part at the provider is <see cref="Authorize"/>: it reads the request the browser was sent with and
/// answers the address the provider would send the browser back to.
/// </summary>
internal sealed class FakeIssuer
{
    public const string Issuer = "https://issuer.test";
    public const string ClientId = "respawn-test";

    private readonly ConcurrentDictionary<string, Grant> _grants = new();
    private RsaSecurityKey _key = NewKey("test-key");
    private int _requests;
    private TaskCompletionSource? _keysHeld;

    /// <summary>A key this provider never publishes, under the name of the one it does.</summary>
    private readonly RsaSecurityKey _otherKey = NewKey("test-key");

    /// <summary>How many requests the app sent the provider, some of them from a background refresh.</summary>
    public int Requests => Volatile.Read(ref _requests);

    /// <summary>The forms the app posted to the token endpoint.</summary>
    public ConcurrentQueue<Dictionary<string, string>> Redemptions { get; } = new();

    /// <summary>When set, the provider answers this status to everything.</summary>
    public HttpStatusCode? Down { get; set; }

    /// <summary>When set, the provider never answers in time: the client's timeout fires.</summary>
    public bool TimesOut { get; set; }

    /// <summary>When set, the token endpoint alone answers this status.</summary>
    public HttpStatusCode? TokenEndpointDown { get; set; }

    /// <summary>When set, the discovery document is this text, answered with 200: not a document at all.</summary>
    public string? DiscoveryBody { get; set; }

    public HttpMessageHandler Handler => new Transport(this);

    /// <summary>RESPAWN_OIDC_PROVIDERS naming this provider, under the issuer given.</summary>
    public static string Providers(string issuer, string? label = null) =>
        JsonSerializer.Serialize(new[] { new { name = "test", label, issuer, client_id = ClientId } });

    /// <summary>The app with its database, configured with this provider and reaching it in memory.</summary>
    public Task<TestApp> StartAppAsync(Dictionary<string, string?>? settings = null)
    {
        var all = new Dictionary<string, string?> { ["RESPAWN_OIDC_PROVIDERS"] = Providers(Issuer) };
        foreach (var (key, value) in settings ?? [])
        {
            all[key] = value;
        }

        return TestApp.StartAsync(all, services =>
            services.AddHttpClient(ProviderSignIn.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Handler));
    }

    /// <summary>The app with this provider and no database: nothing is asked of it yet.</summary>
    public TestApp CreateAppWithoutDatabase() => TestApp.Create(
        new()
        {
            ["RESPAWN_OIDC_PROVIDERS"] = Providers(Issuer),
            ["RESPAWN_DATABASE_URL"] = null,
            ["RESPAWN_DATABASE_URL_FILE"] = Path.Combine(Path.GetTempPath(), $"respawn-no-secret-{Guid.NewGuid():N}"),
        },
        services => services.AddHttpClient(ProviderSignIn.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Handler));

    /// <summary>Sign with a new key from now on, as a provider does from time to time.</summary>
    public void Rotate() => _key = NewKey($"test-key-{Guid.NewGuid():N}");

    /// <summary>Keep the answer to the next requests for the keys until <see cref="ReleaseKeys"/>: a fetch
    /// started in the background cannot land in the middle of a validation.</summary>
    public void HoldKeys() => _keysHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseKeys() => _keysHeld?.TrySetResult();

    /// <summary>Waits until the app's configuration of this provider holds the key it signs with now.</summary>
    public async Task KeyKnownAsync(TestApp app)
    {
        var manager = app.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(ProviderSignIn.Scheme("test")).ConfigurationManager!;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!(await manager.GetConfigurationAsync(CancellationToken.None)).SigningKeys.Any(key => key.KeyId == _key.KeyId))
        {
            Assert.True(DateTime.UtcNow < deadline, "the app never fetched the provider's new key");
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// The visitor signs in at the provider, which sends the browser back: the address of the app it is
    /// sent to, with a code for an ID token of these claims. Every claim a check looks at can be
    /// overridden, or removed with a null; <paramref name="signature"/> signs it another way than a
    /// provider does, or not at all.
    /// </summary>
    public string Authorize(
        Uri request, (string Claim, object? Value)[] claims, TokenSignature signature = TokenSignature.PublishedKey)
    {
        var asked = QueryHelpers.ParseQuery(request.Query);
        Assert.Equal(Issuer + "/authorize", request.GetLeftPart(UriPartial.Path));
        var code = Guid.NewGuid().ToString("N");
        _grants[code] = new Grant(
            asked["redirect_uri"].ToString(), asked["code_challenge"].ToString(), asked["nonce"].ToString(), claims, signature);
        return QueryHelpers.AddQueryString(asked["redirect_uri"].ToString(), new Dictionary<string, string?>
        {
            ["code"] = code,
            ["state"] = asked["state"].ToString(),
        });
    }

    /// <summary>The provider turns the visitor away: the address the browser is sent back to.</summary>
    public static string Deny(Uri request)
    {
        var asked = QueryHelpers.ParseQuery(request.Query);
        return QueryHelpers.AddQueryString(asked["redirect_uri"].ToString(), new Dictionary<string, string?>
        {
            ["error"] = "access_denied",
            ["state"] = asked["state"].ToString(),
        });
    }

    private string IdToken(Grant grant)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var claims = new Dictionary<string, object>
        {
            ["iss"] = Issuer,
            ["aud"] = ClientId,
            ["sub"] = "subject-1",
            ["nonce"] = grant.Nonce,
            ["iat"] = now,
            ["exp"] = now + 300,
            ["email"] = "player@example.org",
            ["email_verified"] = true,
            ["name"] = "Player One",
        };
        foreach (var (claim, value) in grant.Claims)
        {
            if (value is null)
            {
                claims.Remove(claim);
            }
            else
            {
                claims[claim] = value;
            }
        }

        var handler = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
        var credentials = grant.Signature switch
        {
            TokenSignature.PublishedKey => new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
            TokenSignature.OtherKey => new SigningCredentials(_otherKey, SecurityAlgorithms.RsaSha256),
            // The published key, which anyone can read, taken as the secret of an HMAC and named like it:
            // what a validation that lets the token choose its algorithm would check it with.
            TokenSignature.SharedSecret => new SigningCredentials(
                new SymmetricSecurityKey(_key.Rsa.ExportSubjectPublicKeyInfo()) { KeyId = _key.KeyId },
                SecurityAlgorithms.HmacSha256),
            // No credentials: the header says "alg": "none" and the signature is empty.
            TokenSignature.None => null,
            _ => throw new ArgumentOutOfRangeException(nameof(grant), grant.Signature, "not a signature this provider makes"),
        };

        if (!claims.Values.OfType<JsonText>().Any())
        {
            return handler.CreateToken(new SecurityTokenDescriptor { Claims = claims, SigningCredentials = credentials });
        }

        // A value written as it is in the payload: what a serializer would never write, such as the escape
        // of half of a two-part character alone.
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var (claim, value) in claims)
            {
                writer.WritePropertyName(claim);
                if (value is JsonText text)
                {
                    writer.WriteRawValue(text.Json, skipInputValidation: true);
                }
                else
                {
                    JsonSerializer.Serialize(writer, value);
                }
            }

            writer.WriteEndObject();
        }

        var payload = Encoding.UTF8.GetString(buffer.ToArray());
        return credentials is null ? handler.CreateToken(payload) : handler.CreateToken(payload, credentials);
    }

    private static RsaSecurityKey NewKey(string id) => new(RSA.Create(2048)) { KeyId = id };

    private HttpResponseMessage Discovery() => Json(new
    {
        issuer = Issuer,
        authorization_endpoint = $"{Issuer}/authorize",
        token_endpoint = $"{Issuer}/token",
        jwks_uri = $"{Issuer}/jwks",
        response_types_supported = new[] { "code" },
        code_challenge_methods_supported = new[] { "S256" },
    });

    private async Task<HttpResponseMessage> KeysAsync()
    {
        if (_keysHeld is { } held)
        {
            await held.Task;
        }

        var parameters = _key.Rsa.ExportParameters(includePrivateParameters: false);
        return Json(new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    alg = "RS256",
                    kid = _key.KeyId,
                    n = Base64UrlEncoder.Encode(parameters.Modulus),
                    e = Base64UrlEncoder.Encode(parameters.Exponent),
                },
            },
        });
    }

    /// <summary>The token endpoint: a code once, for the client it was given to, with its verifier.</summary>
    private HttpResponseMessage Redeem(Dictionary<string, string> form)
    {
        Redemptions.Enqueue(form);
        var verifier = form.GetValueOrDefault("code_verifier") ?? "";
        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        if (form.GetValueOrDefault("grant_type") != "authorization_code"
            || form.GetValueOrDefault("client_id") != ClientId
            || !_grants.TryRemove(form.GetValueOrDefault("code") ?? "", out var grant)
            || grant.RedirectUri != form.GetValueOrDefault("redirect_uri")
            || grant.Challenge != challenge)
        {
            return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
        }

        return Json(new { access_token = "an-access-token", token_type = "Bearer", expires_in = 300, id_token = IdToken(grant) });
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    /// <summary>A claim's value as the JSON of the ID token says it, written there unchanged.</summary>
    public sealed record JsonText(string Json);

    private sealed record Grant(
        string RedirectUri, string Challenge, string Nonce, (string Claim, object? Value)[] Claims, TokenSignature Signature);

    private sealed class Transport(FakeIssuer issuer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref issuer._requests);
            if (issuer.TimesOut)
            {
                // What HttpClient throws when its timeout fires.
                throw new TaskCanceledException("the request timed out", new TimeoutException());
            }

            if (issuer.Down is { } status)
            {
                return new HttpResponseMessage(status);
            }

            if (request.RequestUri!.AbsolutePath == "/token" && issuer.TokenEndpointDown is { } tokenStatus)
            {
                return new HttpResponseMessage(tokenStatus);
            }

            return request.RequestUri!.AbsolutePath switch
            {
                "/.well-known/openid-configuration" when issuer.DiscoveryBody is { } body =>
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) },
                "/.well-known/openid-configuration" => issuer.Discovery(),
                "/jwks" => await issuer.KeysAsync(),
                "/token" when request.Method == HttpMethod.Post => issuer.Redeem(
                    QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct)).ToDictionary(pair => pair.Key, pair => pair.Value.ToString())),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }
    }
}

/// <summary>How the provider signs an ID token: as a provider does, or in one of the ways the app must refuse.</summary>
internal enum TokenSignature
{
    /// <summary>RS256, with the key the provider publishes.</summary>
    PublishedKey,

    /// <summary>RS256, with a key the provider never publishes, under the name of the one it does.</summary>
    OtherKey,

    /// <summary>HS256, with the published key as the shared secret.</summary>
    SharedSecret,

    /// <summary>Not signed: <c>alg: none</c>.</summary>
    None,
}

/// <summary>A browser signing in through the provider, as the front sends it.</summary>
internal static class ProviderCalls
{
    public const string Start = "/api/v1/auth/oidc/test";

    /// <summary>The navigation that starts a sign-in through the provider, or with <paramref name="link"/> a
    /// link to the signed-in account, from the app's own page.</summary>
    public static Task<HttpResponseMessage> StartAsync(
        this HttpClient browser, string? returnTo = "/", string provider = "test", bool link = false, string? invitation = null)
    {
        var query = new List<string>();
        if (returnTo is not null)
        {
            query.Add("return_to=" + Uri.EscapeDataString(returnTo));
        }

        if (invitation is not null)
        {
            query.Add("invitation=" + Uri.EscapeDataString(invitation));
        }

        var address = $"/api/v1/auth/oidc/{provider}" + (link ? "/link" : "") + (query.Count == 0 ? "" : "?" + string.Join('&', query));
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        return browser.SendAsync(request);
    }

    /// <summary>Starts, signs in at the provider with these claims, and comes back: the app's answer to the
    /// return, which sends the browser on to the app.</summary>
    public static Task<HttpResponseMessage> SignInAsync(
        this HttpClient browser, FakeIssuer issuer, string returnTo = "/", params (string Claim, object? Value)[] claims) =>
        browser.ThroughProviderAsync(issuer, returnTo, link: false, claims);

    /// <summary>The same, with the token of an invitation.</summary>
    public static async Task<HttpResponseMessage> SignInInvitedAsync(
        this HttpClient browser, FakeIssuer issuer, string invitation, params (string Claim, object? Value)[] claims)
    {
        var start = await browser.StartAsync("/", invitation: invitation);
        Assert.Equal(HttpStatusCode.Found, start.StatusCode);
        return await browser.GetAsync(new Uri(issuer.Authorize(start.Headers.Location!, claims)).PathAndQuery);
    }

    /// <summary>The same, as a link of the provider to the signed-in account.</summary>
    public static Task<HttpResponseMessage> LinkAsync(
        this HttpClient browser, FakeIssuer issuer, string returnTo = "/", params (string Claim, object? Value)[] claims) =>
        browser.ThroughProviderAsync(issuer, returnTo, link: true, claims);

    private static async Task<HttpResponseMessage> ThroughProviderAsync(
        this HttpClient browser, FakeIssuer issuer, string returnTo, bool link, (string Claim, object? Value)[] claims)
    {
        var start = await browser.StartAsync(returnTo, link: link);
        Assert.Equal(HttpStatusCode.Found, start.StatusCode);
        return await browser.GetAsync(new Uri(issuer.Authorize(start.Headers.Location!, claims)).PathAndQuery);
    }

    /// <summary>Where the app sent the browser on to.</summary>
    public static string Landing(this HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return response.Headers.Location!.OriginalString;
    }
}
