using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Respawn.Games.Ports;

namespace Respawn.Games.Api;

/// <summary>
/// The wished games' prices, apart from the sync's schedule and the wishlists': every few minutes it asks which
/// countries have games to read (<see cref="IPriceService.GetDueAsync"/>) and has a few of them read, country
/// after country, and sooner when a wishlist was just read (<see cref="IPriceWake"/>). A country that cannot be
/// read is said once and tried again later. Whatever happens here, the sync goes on.
/// </summary>
internal sealed class PriceScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<PriceScheduler> logger, IPriceWake wake)
    : DueScheduler<string>(scopes, clock, logger, Period, "prices", wake)
{
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(15);

    protected override Task<IReadOnlyList<string>> DueAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<IPriceService>().GetDueAsync(ct);

    protected override async Task<Turn?> RunAsync(IServiceProvider services, string country, CancellationToken ct) =>
        await services.GetRequiredService<IPriceService>().ReadAsync(country, ct) is { } read
            ? new Turn(
                read.Read > 0 ? string.Create(CultureInfo.InvariantCulture, $"the store gave the prices of {read.Read} games") : null,
                read.Error is { } error ? new Trouble(SyncWords.Of(error), read.Detail) : null)
            : null;

    protected override string Subject(string key) => $"country {key}";
}
