using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Respawn.Accounts.Tests.Support;
using Respawn.Testing;

namespace Respawn.Accounts.Tests;

/// <summary>The name the other members see of an account: its owner's to choose, never the e-mail address.</summary>
public sealed class DisplayNameTests
{
    private const string DisplayName = "/api/v1/me/display-name";

    private const string Address = "player@example.org";

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, Address)]
    [InlineData(Address, null)]
    [InlineData(null, "ada@localhost")]
    [InlineData("Ada <player@example.org>", null)]
    [InlineData("\u200b", null)]
    public async Task An_account_a_provider_gives_no_name_is_not_shown_by_its_address(string? name, string? username)
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var member = app.Browser();
        await member.RegisterAsync();
        TestDatabase.OpenRegistration();
        using var newcomer = app.Browser();
        Assert.Equal("/", (await newcomer.SignInAsync(issuer, "/", ("name", name), ("preferred_username", username))).Landing());

        var account = await MeAsync(newcomer);
        Assert.Equal(Address, account.GetProperty("email").GetString());
        Assert.Equal("Player", account.GetProperty("display_name").GetString());

        var seen = await SharesAsync(member);
        Assert.Equal(["Player"], Members(seen));
        Assert.DoesNotContain(Address, seen.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Address, "ada", "ada")]
    [InlineData("Nul\0l", null, "Null")]
    [InlineData("Two\nlines", null, "Two lines")]
    [InlineData("\u202eAda", null, "Ada")]
    public async Task The_best_name_a_provider_gives_is_kept_without_what_a_name_may_not_have(string name, string? username, string kept)
    {
        var issuer = new FakeIssuer();
        await using var app = await issuer.StartAppAsync();
        using var browser = app.Browser();

        Assert.Equal("/", (await browser.SignInAsync(issuer, "/", ("name", name), ("preferred_username", username))).Landing());
        Assert.Equal(kept, (await MeAsync(browser)).GetProperty("display_name").GetString());
    }

    [Fact]
    public async Task An_emoji_made_with_a_joiner_is_a_name()
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        const string Emoji = "\U0001F469\u200D\U0001F680";
        Assert.Equal(HttpStatusCode.OK, (await ChangeAsync(browser, Emoji)).StatusCode);
        Assert.Equal(Emoji, (await MeAsync(browser)).GetProperty("display_name").GetString());
    }

    [Fact]
    public async Task A_new_name_is_answered_by_the_account_and_closes_no_session()
    {
        await using var app = await TestApp.StartAsync();
        using var here = app.Browser();
        using var phone = app.Browser();
        var before = await here.RegisterAsync().JsonAsync();
        await phone.LoginAsync("first@example.org", TestApp.Password);

        var changed = await ChangeAsync(here, " Ada ");

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var answered = await changed.JsonAsync();
        Assert.Equal("Ada", answered.GetProperty("display_name").GetString());
        Assert.Equal(before.GetProperty("id").GetString(), answered.GetProperty("id").GetString());
        Assert.True(answered.GetProperty("has_password").GetBoolean());
        Assert.Equal(answered.GetRawText(), (await MeAsync(here)).GetRawText());
        Assert.Equal("Ada", (await MeAsync(phone)).GetProperty("display_name").GetString());
    }

    [Fact]
    public async Task The_other_members_read_the_new_name_where_they_read_the_old_one()
    {
        await using var app = await TestApp.StartAsync();
        using var member = app.Browser();
        await member.RegisterAsync();
        TestDatabase.OpenRegistration();
        using var second = app.Browser();
        await second.RegisterAsync("second@example.org", "second@example.org");
        Assert.Equal(["second@example.org"], Members(await SharesAsync(member)));

        // A name another member has already: names are not unique.
        Assert.Equal(HttpStatusCode.OK, (await ChangeAsync(second, "First")).StatusCode);

        var seen = await SharesAsync(member);
        Assert.Equal(["First"], Members(seen));
        Assert.Equal("First", seen.GetProperty("ask_to_share").GetProperty("new_member").GetString());
        Assert.DoesNotContain("second@example.org", seen.GetRawText(), StringComparison.Ordinal);
    }

    public static TheoryData<string> RefusedNames =>
    [
        "null",
        "\"\"",
        "\"   \"",
        "\"Two\\nlines\"",
        "\"Nul\\u0000l\"",
        "\"\\u200b\"",
        "\"\\u202eAda\"",
        "\"" + new string('a', 101) + "\"",
    ];

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public async Task A_name_that_is_none_is_refused_and_nothing_is_written(string name)
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();
        await browser.RegisterAsync();

        Assert.Equal(
            (HttpStatusCode.UnprocessableEntity, "invalid_request"),
            await browser.PutAsync(DisplayName, Json($$"""{"display_name": {{name}}}"""), TestContext.Current.CancellationToken).RefusalAsync());
        Assert.Equal("First", (await MeAsync(browser)).GetProperty("display_name").GetString());
    }

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public async Task A_registration_refuses_the_same_names(string name)
    {
        await using var app = await TestApp.StartAsync();
        using var browser = app.Browser();

        var body = $$"""{"email": "first@example.org", "password": "{{TestApp.Password}}", "display_name": {{name}}}""";
        Assert.Equal(
            (HttpStatusCode.UnprocessableEntity, "invalid_request"),
            await browser.PostAsync("/api/v1/auth/register", Json(body), TestContext.Current.CancellationToken).RefusalAsync());
        Assert.True((await browser.GetAsync("/api/v1/config", TestContext.Current.CancellationToken).JsonAsync()).GetProperty("first_account").GetBoolean());
    }

    [Fact]
    public async Task Changing_the_name_asks_for_a_session()
    {
        await using var app = await TestApp.StartAsync();
        using var stranger = app.Browser();

        Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), await (await ChangeAsync(stranger, "Ada")).RefusalAsync());
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient browser, string name) =>
        browser.PutAsJsonAsync(DisplayName, new { display_name = name }, TestContext.Current.CancellationToken);

    private static Task<JsonElement> MeAsync(HttpClient browser) =>
        browser.GetAsync("/api/v1/me", TestContext.Current.CancellationToken).JsonAsync();

    private static Task<JsonElement> SharesAsync(HttpClient browser) =>
        browser.GetAsync("/api/v1/me/shares", TestContext.Current.CancellationToken).JsonAsync();

    private static IEnumerable<string?> Members(JsonElement shares) =>
        shares.GetProperty("group").GetProperty("members").EnumerateArray().Select(each => each.GetString());

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
}
