using System.Net;
using Respawn.Testing;

namespace Respawn.Games.Tests;

/// <summary>What every connector does the same way over HTTP: the size of an answer counted on the way,
/// the time a source has, and what an answer other than 200 means. A handler answers from memory.</summary>
public sealed class SourceHttpTests
{
    private const int Max = 1024;

    [Theory]
    [InlineData(0)]
    [InlineData(Max)]
    public async Task A_200_up_to_the_size_allowed_is_read_whole(int size)
    {
        var clock = new TestClock();
        var answer = await SendAsync(_ => Task.FromResult(Ok(new byte[size])), clock, ct: TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.OK, size, clock.GetUtcNow()), (answer.Status, answer.Bytes!.Length, answer.TakenAt));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_200_larger_than_allowed_has_no_bytes_whether_its_length_is_said_or_not(bool lengthSaid)
    {
        var answer = await SendAsync(_ => Task.FromResult(Ok(new byte[Max + 1], lengthSaid)), ct: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Null(answer.Bytes);
    }

    [Fact]
    public async Task An_answer_other_than_200_is_handed_over_without_its_body()
    {
        var answer = await SendAsync(
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent([1, 2, 3]) }), ct: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Null(answer.Bytes);
    }

    [Fact]
    public async Task No_connection_is_a_source_that_did_not_answer()
    {
        var failure = await Assert.ThrowsAsync<SourceException>(
            () => SendAsync(_ => throw new HttpRequestException("connection refused"), ct: TestContext.Current.CancellationToken));

        Assert.Equal((SourceError.Unavailable, "The source did not answer"), (failure.Error, failure.Message));
    }

    [Fact]
    public async Task A_source_slower_than_its_patience_did_not_answer()
    {
        var failure = await Assert.ThrowsAsync<SourceException>(() => SendAsync(
            async ct =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return Ok([]);
            },
            patience: TimeSpan.FromMilliseconds(50), ct: TestContext.Current.CancellationToken));

        Assert.Equal(SourceError.Unavailable, failure.Error);
    }

    [Fact]
    public async Task A_caller_that_gives_up_is_no_failure_of_the_source()
    {
        using var giveUp = new CancellationTokenSource();
        var asking = SendAsync(
            async ct =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return Ok([]);
            },
            ct: giveUp.Token);
        await giveUp.CancelAsync();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        Assert.IsNotType<SourceException>(failure);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, true, SourceError.Refused)]
    [InlineData(HttpStatusCode.Forbidden, true, SourceError.Refused)]
    [InlineData(HttpStatusCode.Unauthorized, false, SourceError.Unreadable)]
    [InlineData(HttpStatusCode.Forbidden, false, SourceError.Unreadable)]
    [InlineData(HttpStatusCode.TooManyRequests, true, SourceError.Unavailable)]
    [InlineData(HttpStatusCode.RequestTimeout, false, SourceError.Unavailable)]
    [InlineData(HttpStatusCode.InternalServerError, true, SourceError.Unavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false, SourceError.Unavailable)]
    [InlineData(HttpStatusCode.BadRequest, true, SourceError.Unreadable)]
    [InlineData(HttpStatusCode.NotFound, true, SourceError.Unreadable)]
    [InlineData(HttpStatusCode.Found, true, SourceError.Unreadable)]
    public void A_status_means_one_error(HttpStatusCode status, bool accessSent, SourceError error) =>
        Assert.Equal(error, SourceHttp.ErrorOf(status, accessSent));

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, SourceError.Refused, "The source refused the key (403)")]
    [InlineData(HttpStatusCode.TooManyRequests, SourceError.Unavailable, "The source asked to come back later (429)")]
    [InlineData(HttpStatusCode.NotFound, SourceError.Unreadable, "The source answered 404")]
    public void A_refusal_says_what_was_answered(HttpStatusCode status, SourceError error, string message)
    {
        var refusal = SourceHttp.Refusal("The source", status, "the key");

        Assert.Equal((error, message), (refusal.Error, refusal.Message));
    }

    [Fact]
    public void An_answer_is_text_only_in_utf8_and_within_its_size()
    {
        var at = DateTimeOffset.UnixEpoch;

        Assert.Equal("é", SourceHttp.Text(new HttpAnswer(HttpStatusCode.OK, [0xC3, 0xA9], at), 2 * 1024 * 1024, "The source"));

        var notText = Assert.Throws<SourceException>(
            () => SourceHttp.Text(new HttpAnswer(HttpStatusCode.OK, [0xC3, 0x28], at), 2 * 1024 * 1024, "The source"));
        Assert.Equal((SourceError.Unreadable, "The source's answer is not text"), (notText.Error, notText.Message));

        var tooLarge = Assert.Throws<SourceException>(
            () => SourceHttp.Text(new HttpAnswer(HttpStatusCode.OK, null, at), 2 * 1024 * 1024, "The source"));
        Assert.Equal((SourceError.Unreadable, "The source's answer is larger than 2 MB"), (tooLarge.Error, tooLarge.Message));
    }

    private static HttpResponseMessage Ok(byte[] body, bool lengthSaid = true) => new(HttpStatusCode.OK)
    {
        Content = lengthSaid ? new ByteArrayContent(body) : new StreamContent(new UnsaidLength(body)),
    };

    private static async Task<HttpAnswer> SendAsync(
        Func<CancellationToken, Task<HttpResponseMessage>> answer,
        TimeProvider? clock = null,
        TimeSpan? patience = null,
        CancellationToken ct = default)
    {
        using var client = new HttpClient(new Answering(answer)) { BaseAddress = new Uri("https://source.example.org/") };
        using var request = new HttpRequestMessage(HttpMethod.Get, "question");
        return await SourceHttp.SendAsync(
            client, request, Max, patience ?? TimeSpan.FromSeconds(10), clock ?? new TestClock(), "The source", ct);
    }

    private sealed class Answering(Func<CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            answer(cancellationToken);
    }

    /// <summary>A body whose length is not said up front, as a chunked answer's.</summary>
    private sealed class UnsaidLength(byte[] body) : MemoryStream(body)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }
}
