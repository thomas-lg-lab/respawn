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
public sealed class WishlistController(IWishlistService wishlist, IPriceService prices) : ControllerBase
{
    /// <summary>The games one answer holds when the request names no limit.</summary>
    private const int DefaultLimit = 100;

    [HttpGet("wishlist")]
    [Authorize]
    [EndpointSummary("The games the signed-in account wishes for")]
    [EndpointDescription(
        "The games of the wishlists of the account's linked stores, read once a day: one item per game, "
        + "however many wishlists hold it. The games ranked by hand first, by rank, then the others, the last "
        + "wished first. A wishlist the store does not show answers no game, as an empty one does. Each game "
        + "has its price in the account's store country (country), once it was read there: every amount in "
        + "cents, the lowest seen since it was first read there, the store's lowest of 30 days, and its "
        + "players' reviews. Read it in parts with offset and limit; total says how many games there are in all.")]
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

    [HttpGet("library/store-country")]
    [Authorize]
    [EndpointSummary("The country the signed-in account's prices are read in")]
    [EndpointDescription(
        "ISO 3166 two letters (FR): the account's own, or the instance's while it chose none (chosen false). "
        + "A store prices a game by the country it sells it in, in that country's currency.")]
    [ProducesResponseType<StoreCountryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<StoreCountryResponse> StoreCountry(CancellationToken ct) =>
        StoreCountryResponse.From(await prices.GetCountryAsync(Caller.Id(User), ct));

    [HttpPut("library/store-country")]
    [Authorize]
    [Produces("application/json")]
    [EndpointSummary("Read the signed-in account's prices in a country")]
    [EndpointDescription(
        "From the next reading on, the wished games are read in that country, in its currency; what was read in "
        + "another stays, and counts again if the account comes back to it. 422 unknown_country for two letters "
        + "that are not a country.")]
    [ProducesResponseType<StoreCountryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<StoreCountryResponse> SetStoreCountry(StoreCountryRequest request, CancellationToken ct) =>
        StoreCountryResponse.From(await prices.SetCountryAsync(Caller.Id(User), request.Country, ct));
}
