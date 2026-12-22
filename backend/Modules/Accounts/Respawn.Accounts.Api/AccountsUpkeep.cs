using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Respawn.Accounts.Ports;
using Respawn.SharedKernel;

namespace Respawn.Accounts.Api;

/// <summary>
/// What the module does on a schedule rather than at each sign-in (<see cref="IAccountService.KeepUpAsync"/>):
/// every period, the expired sessions, the expired API tokens (<see cref="IApiTokenService.DeleteExpiredAsync"/>)
/// and the ended invitations are deleted and every account is put back in the default group.
/// Until a turn ends (the first one after the start, or the next one after a turn that failed or was
/// skipped), they come soon rather than a period apart. The app runs as one replica.
///
/// Nothing here can stop the app: a turn that fails says so and the next one tries again. A trouble
/// that lasts (no database yet) is said once, when it starts or changes, and once more when it is over.
/// A turn made while the database's schemas are being migrated is skipped in silence; the next one,
/// which comes soon, says so if the migration is still under way.
/// </summary>
internal sealed class AccountsUpkeep(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AccountsUpkeep> logger)
    : BackgroundService
{
    /// <summary>How often, once a turn ended.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromHours(1);

    /// <summary>When the next turn comes while none has ended: after the start, as the Games schedules'
    /// first look, so that an app restarted more often than every period still makes its turns, and
    /// after a turn that failed or was skipped, so that one is not put off a whole period. Not at once,
    /// while the database is still being connected to and migrated, which starts with the app.</summary>
    public static readonly TimeSpan Soon = TimeSpan.FromMinutes(5);

    /// <summary>Why the last turn failed, to say it once and not at every turn.</summary>
    private string? _lastFailure;

    /// <summary>Whether the last turn was skipped because the database's schemas were being migrated.</summary>
    private bool _skippedBusy;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Soon, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                // Counted from the turn's end.
                timer.Period = await TurnAsync(stoppingToken) ? Period : Soon;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }

    /// <summary>One turn. True when it ended.</summary>
#pragma warning disable CA1031 // a turn that fails, whatever the reason, must not stop the schedule, nor the app
    internal async Task<bool> TurnAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var closed = await scope.ServiceProvider.GetRequiredService<IAccountService>().KeepUpAsync(ct);
            var expired = await scope.ServiceProvider.GetRequiredService<IApiTokenService>().DeleteExpiredAsync(ct);
            logger.LogDebug("accounts upkeep: {Closed} expired sessions and {Expired} expired API tokens deleted", closed, expired);
            if (_lastFailure is not null)
            {
                logger.LogInformation("accounts upkeep: back");
                _lastFailure = null;
            }

            _skippedBusy = false;
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (!_skippedBusy && DatabaseUnavailableException.OnlyBusy(ex))
        {
            logger.LogDebug("accounts upkeep: skipped a turn, the database is being migrated");
            _skippedBusy = true;
            return false;
        }
        catch (Exception ex)
        {
            _skippedBusy = DatabaseUnavailableException.OnlyBusy(ex);
            var line = ex.Message.Split('\n', 2)[0].Trim();
            var reason = line.Length > 0 ? line : ex.GetType().Name;
            if (reason != _lastFailure)
            {
                logger.LogWarning("accounts upkeep: did not end: {Reason}; not said again while it lasts", reason);
                _lastFailure = reason;
            }

            return false;
        }
    }
#pragma warning restore CA1031
}
