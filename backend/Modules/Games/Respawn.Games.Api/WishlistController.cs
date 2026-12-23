using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Respawn.Games.Ports;
using Respawn.SharedKernel;

namespace Respawn.Games.Api;

[ApiController]
[Route("api/v1")]
[Produces("application/json")]
[GamesRefusals]
public sealed class WishlistController(IWishlistService wishlist) : ControllerBase
{
    /// <summary>The games one answer holds when the request names no limit.</summary>
    private const int DefaultLimit = 100;

    [HttpGet("wishlist")]
    [Authorize]
    [EndpointSummary("The games the signed-in account wishes for")]
    [EndpointDescription(
        "The games of the wishlists of the account's linked stores, read once a day: one item per game, "
        + "however many wishlists hold it. The games ranked by hand first, by rank, then the others, the last "
        + "wished first. A wishlist the store does not show answers no game, as an empty one does. Read it in "
        + "parts with offset and limit; total says how many games there are in all.")]
    [ProducesResponseType<WishlistResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<WishlistResponse> Get(
        [FromQuery, Range(0, int.MaxValue), Description("How many games to skip, in the wishlist's order.")]
        int offset = 0,
        [FromQuery, Range(1, Limits.WishlistPage), Description("The most games to answer with.")]
        int limit = DefaultLimit,
        CancellationToken ct = default) =>
        WishlistResponse.From(await wishlist.GetAsync(Caller.Id(User), offset, limit, ct), offset, limit);
}
