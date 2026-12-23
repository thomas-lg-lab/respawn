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
    [HttpGet("wishlist")]
    [Authorize]
    [EndpointSummary("The games the signed-in account wishes for")]
    [EndpointDescription(
        "The games of the wishlists of the account's linked stores, read once a day: one item per game, "
        + "however many wishlists hold it. The games ranked by hand first, by rank, then the others, the last "
        + "wished first. A wishlist the store does not show answers no game, as an empty one does.")]
    [ProducesResponseType<WishlistResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<WishlistResponse> Get(CancellationToken ct) =>
        WishlistResponse.From(await wishlist.GetAsync(Caller.Id(User), ct));
}
