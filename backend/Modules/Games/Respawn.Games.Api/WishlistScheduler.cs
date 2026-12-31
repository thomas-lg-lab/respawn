using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Respawn.Games.Ports;

namespace Respawn.Games.Api;

/// <summary>
/// The reading of the stores' wishlists, apart from the sync's schedule: every little while it asks which
/// linked accounts were not read today (<see cref="IWishlistService.GetDueAsync"/>) and has them read one
/// after the other; a wishlist read wakes the price schedule. Whatever happens here, the sync goes on.
/// </summary>
internal sealed class WishlistScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WishlistScheduler> logger, IScheduleWake wake, IPriceWake prices)
    : DueScheduler(scopes, clock, logger, Period, "wishlist", wake)
{
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(15);

    protected override Task<IReadOnlyList<Guid>> DueAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<IWishlistService>().GetDueAsync(ct);

    protected override async Task<Turn?> RunAsync(IServiceProvider services, Guid account, CancellationToken ct)
    {
        if (await services.GetRequiredService<IWishlistService>().ReadAsync(account, ct) is not { } import)
        {
            return null;
        }

        if (import.Wished is not null)
        {
            prices.Wake();
        }

        return new Turn(
            import.Wished is { } wished ? $"{wished} wished" : null,
            import.Error is { } error ? new Trouble(SyncWords.Of(error), import.Detail) : null);
    }
}
