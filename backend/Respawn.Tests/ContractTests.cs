using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Respawn.Host.Errors;
using Respawn.Host.Http;
using Respawn.SharedKernel;
using Respawn.Testing;

namespace Respawn.Tests;

/// <summary>What the runtime expects of the app whatever its state.</summary>
public sealed class ContractTests
{
    [Fact]
    public async Task Healthz_answers_without_database_or_secrets()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        var body = await client.GetAsync("/healthz", TestContext.Current.CancellationToken).JsonAsync();
        Assert.Equal("ok", body.GetProperty("status").GetString());
    }

    // What protects the state of a navigation through another site (a Steam link, a sign-in through a
    // provider) is kept in memory: the default key ring would write its keys under the user's home,
    // outside /tmp and the data directory, wherever the app runs with a home it can write.
    [Fact]
    public async Task The_keys_of_a_navigation_stay_in_memory()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/healthz", TestContext.Current.CancellationToken).StatusAsync());

        var repository = Assert.IsType<KeysInMemory.MemoryXmlRepository>(
            app.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository);
        var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("a navigation");
        Assert.Equal("state", protector.Unprotect(protector.Protect("state")));
        // The key that protected it is the one kept in memory, not one written anywhere else.
        Assert.Contains(repository.GetAllElements(), element => element.Name.LocalName == "key");
    }

    [Fact]
    public async Task The_page_is_served_without_database()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        var response = await client.GetAsync("/", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("respawn", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.StartsWith("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    // The front routes its own addresses: each gets the document, and the front shows the screen.
    [Theory]
    [InlineData("/sign-in")]
    [InlineData("/any/address/of/the/front")]
    [InlineData("/games/half-life.2")]
    [InlineData("/users/j.doe")]
    public async Task An_address_of_the_front_gets_its_document(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<rs-root", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    // What is a file is what the build ships, not what an address looks like: a screen may end like
    // a file, and gets the document whatever asks for it. So the answer needs no word to a cache.
    [Theory]
    [InlineData("/games/archive.zip", "text/html,application/xhtml+xml,*/*;q=0.8")]
    [InlineData("/games/archive.zip", "*/*")]
    [InlineData("/users/someone@example.com", "*/*")]
    [InlineData("/theme.css", "text/css,*/*;q=0.1")]
    public async Task A_screen_that_ends_like_a_file_gets_the_document_whatever_asks(string path, string accept)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Accept", accept);

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<rs-root", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Contains("'nonce-", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Empty(response.Headers.Vary);
    }

    // Where only the build puts files, nothing there is a missing file, to a browser that goes there
    // too: a script or a font of an older build gets a 404, never a page.
    [Theory]
    [InlineData("/main-MISSING0.js")]
    [InlineData("/styles-5INURTSO.css")]
    [InlineData("/media/inter-latin-wght-normal-NRMW37G5.woff2")]
    [InlineData("/media/anything")]
    [InlineData("//media/anything")]
    public async Task A_file_of_the_build_that_is_missing_stays_missing(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, AsWritten(client, path));
        request.Headers.TryAddWithoutValidation("Accept", "text/html");

        Assert.Equal((HttpStatusCode.NotFound, "http_error"), await client.SendAsync(request, TestContext.Current.CancellationToken).RefusalAsync());
    }

    // A file the build ships is served as it is, to a browser that goes to it too.
    [Fact]
    public async Task A_file_asked_as_a_page_is_still_the_file()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/favicon.svg");
        request.Headers.TryAddWithoutValidation("Accept", "text/html");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
    }

    // A slash after a file's name: the file system says the file is there, then refuses to open it.
    // Such an address is no file: a screen like any other, or a missing file where only files are.
    [Theory]
    [InlineData("/favicon.svg/")]
    [InlineData("/favicon.svg//")]
    [InlineData("/index.html/")]
    [InlineData("/main-QX2ZHB7T.js/")]
    public async Task A_slash_after_a_file_of_the_front_is_a_screen(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<rs-root", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(0, app.Logs.Count("unhandled error"));
    }

    [Theory]
    [InlineData("/docs/init.js/")]
    [InlineData("/docs/index.html/")]
    [InlineData("/docs/LICENSE/")]
    [InlineData("//docs/index.html")]
    [InlineData("//docs/LICENSE")]
    public async Task A_slash_too_many_around_a_file_the_server_answers_for_is_a_missing_file(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        Assert.Equal((HttpStatusCode.NotFound, "http_error"), await client.GetAsync(AsWritten(client, path), TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal(0, app.Logs.Count("unhandled error"));
    }

    // The front's components bring their styles as style elements, which the policy only lets through
    // with the nonce of the response: the document and its policy must name the same one.
    [Theory]
    [InlineData("/")]
    [InlineData("/sign-in")]
    [InlineData("/index.html")]
    [InlineData("//index.html")]
    [InlineData("//favicon.svg")]
    public async Task The_document_carries_the_nonce_its_policy_allows(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var response = await client.GetAsync(AsWritten(client, path), TestContext.Current.CancellationToken);
        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        var nonce = Regex.Match(policy, "'nonce-([A-Za-z0-9+/=]+)'").Groups[1].Value;

        Assert.Equal($"default-src 'self'; style-src 'self' 'nonce-{nonce}'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'", policy);
        Assert.Equal(16, Convert.FromBase64String(nonce).Length);
        var document = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains($"ngCspNonce=\"{nonce}\"", document, StringComparison.Ordinal);
        Assert.DoesNotContain("RESPAWN_CSP_NONCE", document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_nonce_is_never_used_twice_and_the_document_never_kept()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var first = await client.GetAsync("/", TestContext.Current.CancellationToken);
        var second = await client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.NotEqual(
            first.Headers.GetValues("Content-Security-Policy").Single(),
            second.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-store", first.Headers.CacheControl?.ToString());
        // Nothing a browser could ask "has it changed?" about: that answer would keep an old nonce.
        Assert.Null(first.Headers.ETag);
        Assert.Null(first.Content.Headers.LastModified);
    }

    [Fact]
    public async Task Asking_only_for_the_headers_of_the_document_gets_no_body()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        using var request = new HttpRequestMessage(HttpMethod.Head, "/sign-in");
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Contains("'nonce-", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    // Only the document needs the nonce: every other answer keeps the policy with no exception in it.
    [Theory]
    [InlineData("/healthz")]
    [InlineData("/favicon.svg")]
    [InlineData("/main-QX2ZHB7T.js")]
    [InlineData("/api/v1/openapi.json")]
    public async Task What_is_not_the_document_allows_no_style_element(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("default-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    // A file named after its content is kept for a year: what is answered in its place must not be.
    // Nor any other error without a body of its own, outside the API too.
    [Theory]
    [InlineData("/api/v1/nothing", null, null, HttpStatusCode.NotFound)]
    [InlineData("/healthz/nothing", null, null, HttpStatusCode.NotFound)]
    [InlineData("/main-MISSING0.js", null, null, HttpStatusCode.NotFound)]
    [InlineData("/main-QX2ZHB7T.js", "If-Match", "\"nope\"", HttpStatusCode.PreconditionFailed)]
    [InlineData("/main-QX2ZHB7T.js", "Range", "bytes=9000-9999", HttpStatusCode.RequestedRangeNotSatisfiable)]
    public async Task An_error_without_a_body_of_its_own_is_kept_by_nobody(string path, string? header, string? value, HttpStatusCode status)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (header is not null)
        {
            request.Headers.TryAddWithoutValidation(header, value);
        }

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal((status, "http_error"), await response.RefusalAsync());
        Assert.Contains(HostErrors.HttpErrors, error => error.Status == (int)status);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/main-QX2ZHB7T.js", "public, max-age=31536000, immutable")]
    [InlineData("/chunk-f7g-vKq6.js", "public, max-age=31536000, immutable")]
    [InlineData("/theme.js", "no-cache")]
    [InlineData("/user-settings.js", "no-cache")]
    [InlineData("/favicon.svg", "no-cache")]
    public async Task A_file_of_the_front_is_kept_only_when_named_after_its_content(string path, string caching)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(caching, response.Headers.CacheControl?.ToString());
        Assert.StartsWith("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    // The page that draws the API's description: open, with no database, and with a policy of its own
    // that reaches nothing else.
    [Theory]
    [InlineData("/docs")]
    [InlineData("/docs/")]
    public async Task The_api_page_is_served_without_database(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("swagger-ui", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(
            "default-src 'self'; img-src 'self' data:; base-uri 'self'; form-action 'self'; frame-ancestors 'none'",
            response.Headers.GetValues("Content-Security-Policy").Single());
    }

    // The licence of what the page ships comes with it, under the name its library gives it: no
    // extension. It is there to be read; a file of a kind the app does not know is still not served.
    [Fact]
    public async Task The_licence_shipped_with_the_api_page_can_be_read()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var licence = await client.GetAsync("/docs/LICENSE", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, licence.StatusCode);
        Assert.Equal("text/plain", licence.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", licence.Content.Headers.ContentType?.CharSet);
        Assert.Equal("nosniff", licence.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("licence", await licence.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NotFound, await client.GetAsync("/docs/bundle.unknown", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/sign-in")]
    [InlineData("/docs-of-the-front")]
    [InlineData("/healthz")]
    [InlineData("/api/v1/openapi.json")]
    public async Task The_policy_of_the_api_page_reaches_nothing_else(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("data:", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    // The document never stands in for an answer of the API, nor for a file that is not there.
    [Theory]
    [InlineData("GET", "/api/v1/nothing", HttpStatusCode.NotFound)]
    [InlineData("GET", "/api", HttpStatusCode.NotFound)]
    [InlineData("GET", "/healthz/nothing", HttpStatusCode.NotFound)]
    [InlineData("GET", "/readyz/nothing", HttpStatusCode.NotFound)]
    [InlineData("GET", "/main-MISSING0.js", HttpStatusCode.NotFound)]
    [InlineData("GET", "/docs/nothing", HttpStatusCode.NotFound)]
    [InlineData("GET", "/docs/nothing.js", HttpStatusCode.NotFound)]
    [InlineData("GET", "/api/v1/nothing.zip", HttpStatusCode.NotFound)]
    [InlineData("GET", "/api/v1/auth/login", HttpStatusCode.MethodNotAllowed)]
    [InlineData("POST", "/api/v1/me", HttpStatusCode.MethodNotAllowed)]
    [InlineData("POST", "/sign-in", HttpStatusCode.NotFound)]
    public async Task What_is_not_the_front_keeps_its_own_answer(string method, string path, HttpStatusCode status)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        Assert.Equal((status, "http_error"), await client.SendAsync(request, TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Theory]
    [InlineData("/api/v1/me")]
    [InlineData("/api/v1/nothing")]
    public async Task An_answer_of_the_api_is_kept_by_nobody_unless_its_route_says_so(string path)
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Data_routes_answer_503_without_database()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        Assert.Equal(
            (HttpStatusCode.ServiceUnavailable, "database_unavailable"),
            await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).RefusalAsync());

        // Someone who says they are signed in cannot be told otherwise without the database.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        request.Headers.Add("Cookie", "respawn_session=anything");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "database_unavailable"), await client.SendAsync(request, TestContext.Current.CancellationToken).RefusalAsync());

        // Without a session there is nothing to look up: the answer does not wait for the database.
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await client.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).RefusalAsync());
    }

    [Fact]
    public async Task The_database_is_picked_up_when_its_file_appears()
    {
        TestDatabase.EnsureCreated();
        var file = Path.Combine(TestFiles.Directory("secrets"), "database-url");
        await using var app = TestApp.Offline(file);
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).StatusAsync());

        // The plain URI a managed database hands out. The next request starts an attempt, in the background.
        await File.WriteAllTextAsync(file, TestDatabase.Url + "\n", TestContext.Current.CancellationToken);
        await app.ReadyAsync(client);
        Assert.Equal(HttpStatusCode.OK, await client.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).StatusAsync());
    }

    [Fact]
    public async Task A_forged_remote_user_header_gives_no_access()
    {
        await using var app = await TestApp.StartAsync();
        using var owner = app.Browser();
        await owner.RegisterAsync();

        using var stranger = app.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        request.Headers.Add("Remote-User", "first@example.org");
        request.Headers.Add("Remote-Groups", "admins");
        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await stranger.SendAsync(request, TestContext.Current.CancellationToken).RefusalAsync());
    }

    // The front asks for /me at every load before signing in, and anyone may ask as often as they like.
    [Fact]
    public async Task A_request_without_a_session_writes_nothing_to_the_log()
    {
        await using var app = TestApp.Offline();
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, await client.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).StatusAsync());
        Assert.DoesNotContain("Session was challenged", app.Logs.Text, StringComparison.Ordinal);
    }

    // No route takes more than a few hundred bytes: a larger body is not read, whoever sends it.
    [Fact]
    public async Task A_body_larger_than_any_route_takes_is_not_read()
    {
        TestDatabase.EnsureCreated();
        await using var app = TestApp.Create();
        app.UseKestrel(0); // the in-process server applies no limit to a body
        using var client = app.CreateClient();
        await app.ReadyAsync(client);
        using var body = new StringContent($$"""{"email": "{{new string('a', 100_000)}}", "password": "x"}""", Encoding.UTF8, "application/json");
        Assert.Equal(
            (HttpStatusCode.RequestEntityTooLarge, "http_error"),
            await client.PostAsync("/api/v1/auth/login", body, TestContext.Current.CancellationToken).RefusalAsync());
    }

    /// <summary>The routes anyone may reach. A route of the API is added here on purpose, with
    /// [AllowAnonymous] on it.</summary>
    private static readonly string[] OpenRoutes =
    [
        "GET /healthz",
        "GET /readyz",
        "GET /api/v1/openapi.json",
        "GET /api/v1/config",
        "POST /api/v1/auth/register",
        "POST /api/v1/auth/login",
        "POST /api/v1/auth/logout",
        "GET /api/v1/auth/oidc/{provider}",
        "GET /api/v1/auth/oidc/{provider}/link",
        "GET /api/v1/auth/oidc/{provider}/callback",
        "POST /api/v1/invitations/check",
        "POST /api/v1/invitations/hold",
    ];

    // Asked of the routes the app really has, not of its description: a route left out of the description
    // is a route all the same.
    [Fact]
    public async Task Every_route_asks_for_a_session_unless_it_is_known_to_be_open()
    {
        await using var app = await TestApp.StartAsync();
        using var client = app.Browser();
        var routes = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(method => (Method: method, Path: "/" + endpoint.RoutePattern.RawText!.TrimStart('/'), endpoint.Metadata)))
            .ToList();

        // Every route of the API is under its version; the only others say the process is up, and ready.
        Assert.All(routes.Where(route => route.Path is not ("/healthz" or "/readyz")), route => Assert.StartsWith("/api/v1/", route.Path, StringComparison.Ordinal));

        var open = routes
            .Where(route => route.Metadata.GetMetadata<IAuthorizeData>() is null || route.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .ToList();
        Assert.Equal(OpenRoutes.Order(StringComparer.Ordinal), open.Select(route => $"{route.Method} {route.Path}").Order(StringComparer.Ordinal));

        var closed = routes.Except(open).ToList();
        Assert.NotEmpty(closed);
        foreach (var route in closed)
        {
            // An address the route answers: an id where it wants one, any word elsewhere.
            var path = Regex.Replace(route.Path, @"\{[^}]*\}", part => part.Value.Contains(":guid", StringComparison.Ordinal) ? Guid.Empty.ToString() : "x");
            using var request = new HttpRequestMessage(new HttpMethod(route.Method), path);
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

            // A navigation never answers an error to the browser it was sent through: it goes back to the
            // app, which is told it failed.
            if (route.Metadata.GetMetadata<NavigationAttribute>() is not null)
            {
                Assert.True(response.StatusCode == HttpStatusCode.Found, $"{route.Method} {route.Path} answered {response.StatusCode} with no session");
                Assert.StartsWith("/", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
                continue;
            }

            var refusal = (response.StatusCode, Code: response.Content.Headers.ContentLength == 0 ? null : (await response.JsonAsync()).GetProperty("error").GetProperty("code").GetString());
            Assert.True(refusal == (HttpStatusCode.Unauthorized, "not_signed_in"), $"{route.Method} {route.Path} answered {refusal} with no session");
        }
    }

    [Fact]
    public async Task The_openapi_description_is_published()
    {
        await using var app = await TestApp.StartAsync();
        using var client = app.Browser();
        var paths = (await ApiDescription.ReadAsync(client)).Paths;
        Assert.True(paths.TryGetProperty("/api/v1/me", out _));
        Assert.True(paths.TryGetProperty("/api/v1/auth/login", out _));
        Assert.False(paths.TryGetProperty("/healthz", out _));
        Assert.False(paths.TryGetProperty("/readyz", out _));
        // The page that draws this description is not part of what it describes.
        Assert.DoesNotContain(paths.EnumerateObject(), path => path.Name.StartsWith("/docs", StringComparison.Ordinal));
    }

    // The front's types are generated from the description: it must say what the API really answers.
    [Fact]
    public async Task The_openapi_description_matches_what_the_api_answers()
    {
        await using var app = await TestApp.StartAsync();
        using var client = app.Browser();
        var api = await ApiDescription.ReadAsync(client);
        var document = api.Document;

        // Fields are spelled as on the wire, in snake_case.
        Assert.Contains("display_name", api.Fields("UserResponse"));
        Assert.DoesNotContain("displayName", api.Fields("UserResponse"));

        // Every route that declares a refusal still describes a success: declaring one answer by hand
        // hides the one the framework would have inferred, and the front then gets no type for it. A
        // route the browser is sent through succeeds with a redirect.
        var withoutSuccess =
            from operation in api.Operations()
            let statuses = operation.Operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ToList()
            where statuses.Any(status => status[0] is '4' or '5') && !statuses.Any(status => status[0] is '2' or '3')
            select $"{operation.Method} {operation.Path}";
        Assert.Empty(withoutSuccess);

        // Every route described is under the API's version, and every refusal it declares is in the one
        // error format, as JSON and nothing else: the front reads a refusal's code from it, whatever the route.
        Assert.All(api.Operations(), operation => Assert.StartsWith("/api/v1/", operation.Path, StringComparison.Ordinal));
        var otherRefusals =
            from operation in api.Operations()
            from response in operation.Operation.GetProperty("responses").EnumerateObject()
            where response.Name[0] is '4' or '5'
            let types = response.Value.TryGetProperty("content", out var content) ? content.EnumerateObject().ToList() : []
            where types.Count == 0 || types.Any(type => type.Name != "application/json"
                || !(type.Value.GetProperty("schema").TryGetProperty("$ref", out var schema)
                    && schema.GetString()!.EndsWith("/ErrorResponse", StringComparison.Ordinal)))
            select $"{operation.Method} {operation.Path} {response.Name}";
        Assert.Empty(otherRefusals);
        Assert.Equal(
            ["error"],
            api.Schemas.GetProperty("ErrorResponse").TryGetProperty("required", out var required) ? required.EnumerateArray().Select(field => field.GetString()) : []);

        // A number is described as a number, never as "a number or a string".
        Assert.DoesNotContain("\"string\"", NumberTypes(document));

        // The same document wherever it is asked: no address of the host in it.
        Assert.False(document.TryGetProperty("servers", out var servers) && servers.GetArrayLength() > 0);
    }

    // What the pipeline answers whatever the route does is said by each route it reaches, or a client typed
    // from the description has no type for it: the site guard's 403 to a request that changes something, the
    // rate limiter's 429 where one counts (a navigation goes back to the app instead), and the 422 of a body
    // that is not what the route reads.
    [Fact]
    public async Task Every_route_describes_what_the_pipeline_may_answer_it()
    {
        await using var app = await TestApp.StartAsync();
        using var client = app.Browser();
        var api = await ApiDescription.ReadAsync(client);
        var limited = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>() is not null
                && endpoint.Metadata.GetMetadata<DisableRateLimitingAttribute>() is null
                && endpoint.Metadata.GetMetadata<NavigationAttribute>() is null)
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods.Select(method =>
                $"{method} /{Regex.Replace(endpoint.RoutePattern.RawText!.TrimStart('/'), @"\{\**(\w+)[^}]*\}", "{$1}")}"))
            .ToHashSet();
        Assert.Contains("POST /api/v1/auth/login", limited);

        var unsaid =
            from operation in api.Operations()
            let route = $"{operation.Method} {operation.Path}"
            let statuses = api.Statuses(operation.Path, operation.Method.ToLowerInvariant())
            from status in new[]
            {
                operation.Method is "POST" or "PUT" or "PATCH" or "DELETE" ? "403" : null,
                limited.Contains(route) ? "429" : null,
                operation.Operation.TryGetProperty("requestBody", out _) ? "422" : null,
            }
            where status is not null && !statuses.Contains(status)
            select $"{route} {status}";
        Assert.Empty(unsaid);
    }

    // An answer that holds one of a few words says which, so the front's types list them and a word misspelt
    // there does not compile. A field that may be null says it too.
    [Fact]
    public async Task A_field_that_answers_a_closed_set_of_words_says_them()
    {
        await using var app = await TestApp.StartAsync();
        using var client = app.Browser();
        var api = await ApiDescription.ReadAsync(client);
        Assert.Equal(["scheduled", "manual"], api.Words("SyncRunResponse", "trigger"));
        Assert.Equal(["succeeded", "nothing_visible", "failed"], api.Words("SyncRunResponse", "outcome"));
        Assert.Equal(["not_configured", "refused", "unavailable", "unreadable", ""], api.Words("SyncRunResponse", "error"));
        Assert.Equal(["review", "readings"], api.Words("YearResponse", "source"));
        Assert.Equal(["review", "readings"], api.Words("GameMonthResponse", "source"));
        Assert.Equal(["review", "readings", ""], api.Words("LibraryMonthResponse", "source"));
        Assert.Equal(["fr", "en"], api.Words("SettingsResponse", "language"));
        Assert.Equal(["system", "dark", "light"], api.Words("SettingsResponse", "theme"));
        Assert.Equal(["pixel", "plain"], api.Words("SettingsResponse", "character"));
        Assert.Equal(["library", "opinions", "activity"], api.Words("ShareResponse", "scope"));
    }

    /// <summary>Every "type" of the description that is a list naming a number, as written.</summary>
    private static string NumberTypes(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => string.Concat(element.EnumerateObject().Select(property =>
                property.Name == "type" && property.Value.ValueKind == JsonValueKind.Array
                    && property.Value.EnumerateArray().Any(type => type.GetString() is "integer" or "number")
                    ? property.Value.GetRawText()
                    : NumberTypes(property.Value))),
            JsonValueKind.Array => string.Concat(element.EnumerateArray().Select(NumberTypes)),
            _ => "",
        };

    /// <summary>The address of a path with its slashes as written: a relative address that starts with two
    /// of them names another host.</summary>
    private static Uri AsWritten(HttpClient client, string path) => new(client.BaseAddress!.GetLeftPart(UriPartial.Authority) + path);
}
