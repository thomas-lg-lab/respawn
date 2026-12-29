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
        + "however many wishlists hold it. A wishlist the store does not show answers no game, as an empty one "
        + "does. sort orders them: order (the default), the games ranked by hand first, by rank, then the others, "
        + "the last wished first; fit, the closest to the account's taste first; discount, the biggest discount "
        + "of today first. Each game has its price in the account's store country (country), once it was read "
        + "there: every amount in cents, the lowest seen since it was first read there, the store's lowest of "
        + "30 days, and its players' reviews. Each game has its score against the taste the next games are "
        + "proposed by, worked out from the whole library at each request (null when the taste shares nothing "
        + "with it), and its reason: what it shares with the taste, and the games played closest to it. Each has how long it takes at a normal pace "
        + "(normally_seconds), and in unplayed the games of the library never launched that are close to it, three "
        + "at most, none when none is close enough. With q, "
        + "what the account feels like playing in its own words, as for the next games: the games that answer "
        + "it instead, the best answer first, whatever sort says, the reason's features being what answered; wish "
        + "says what was understood. Read it in parts with offset and limit; total says how many games there are, and wished how many are "
        + "wished in all, whatever q.")]
    [ProducesResponseType<WishlistResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<WishlistResponse> Get(
        [FromQuery, Range(0, int.MaxValue), Description("How many games to skip, in the wishlist's order.")]
        int offset = 0,
        [FromQuery, Range(1, Limits.WishlistPage), Description("The most games to answer with.")]
        int limit = DefaultLimit,
        [FromQuery, RegularExpression(WishlistSorts.Pattern), Description("The order: order (as the account ordered its wishlists), fit (the closest to its taste first) or discount (the biggest discount of today first).")]
        string sort = WishlistSorts.Order,
        [FromQuery(Name = "q"), StringLength(Wishes.MostCharacters)]
        [Description("What the account feels like playing, in its own words, 200 characters at most. None when absent or blank.")]
        string? q = null,
        CancellationToken ct = default) =>
        WishlistResponse.From(await wishlist.GetAsync(Caller.Id(User), WishlistSorts.Parse(sort), q, offset, limit, ct), offset, limit);

    [HttpGet("games/{id:guid}/prices")]
    [Authorize]
    [EndpointSummary("The prices a game had in the signed-in account's country")]
    [EndpointDescription(
        "Each price it had in the account's store country, the earliest first, as the readings of the wished "
        + "games found them: only its changes are kept, each from the reading that found it first (started_at) "
        + "to the one that found it changed (ended_at, null while it holds), with the last reading that found it "
        + "(last_seen_at). Of any game of the catalogue: one never read there with a price has none.")]
    [ProducesResponseType<PriceHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<PriceHistoryResponse> PriceHistory(Guid id, CancellationToken ct) =>
        PriceHistoryResponse.From(await prices.GetHistoryAsync(Caller.Id(User), id, ct));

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

internal static class WishlistSorts
{
    public const string Order = "order";

    public const string Pattern = "^(order|fit|discount)$";

    public static WishlistSort Parse(string sort) =>
        sort switch
        {
            "fit" => WishlistSort.Fit,
            "discount" => WishlistSort.Discount,
            _ => WishlistSort.Order,
        };
}
