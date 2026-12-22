using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Respawn.Games.Ports;
using Respawn.SharedKernel;

namespace Respawn.Games.Api;

[ApiController]
[Route("api/v1/members")]
[Produces("application/json")]
[GamesRefusals]
public sealed class MembersController(IMemberService members) : ControllerBase
{
    /// <summary>The games one answer holds when the request names no limit.</summary>
    private const int DefaultLimit = 100;

    [HttpGet]
    [Authorize]
    [EndpointSummary("The members who share something with the signed-in account")]
    [EndpointDescription(
        "Every account that shares at least one part of what it plays (library, opinions, activity) with a "
        + "group the signed-in account is in, in the order of their display names, with what each shares. "
        + "The signed-in account is never listed; an account that shares nothing is not either.")]
    [ProducesResponseType<MembersResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<MembersResponse> Get(CancellationToken ct) =>
        new([.. (await members.GetMembersAsync(Caller.Id(User), ct)).Select(MemberResponse.From)]);

    [HttpGet("{id:guid}/library")]
    [Authorize]
    [EndpointSummary("The library a member shares with the signed-in account")]
    [EndpointDescription(
        "The games of a member who shares their library, one item per game, read in parts with offset and "
        + "limit. Each holds the time played; the status set by hand, the favourite and the endless mark only "
        + "when the member shares their opinions; the last session, the recent time and the status from play "
        + "only when they share their activity. What a part not shared holds is null. An account that does not "
        + "share its library with the signed-in account, or does not exist, answers 404 unknown_member alike.")]
    [ProducesResponseType<MemberLibraryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<MemberLibraryResponse> Library(
        [Description("The member, by their account id.")] Guid id,
        [FromQuery, RegularExpression(MemberSorts.Pattern), Description("The order: name (A to Z) or playtime (the most played first). What an order cannot place comes last.")]
        string sort = Sorts.Name,
        [FromQuery, Range(0, int.MaxValue), Description("How many games to skip, in that order.")]
        int offset = 0,
        [FromQuery, Range(1, Limits.LibraryPage), Description("The most games to answer with.")]
        int limit = DefaultLimit,
        CancellationToken ct = default)
    {
        var page = await members.GetLibraryAsync(Caller.Id(User), id, Sorts.Parse(sort), offset, limit, ct);
        return new MemberLibraryResponse(
            MemberResponse.From(page.Member), page.Total, offset, limit, [.. page.Games.Select(MemberGameResponse.From)]);
    }
}

/// <summary>The orders of a member's library: not by the last session, which is the activity's.</summary>
internal static class MemberSorts
{
    public const string Pattern = "^(name|playtime)$";
}
