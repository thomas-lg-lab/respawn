using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Respawn.Accounts.Ports;
using Respawn.SharedKernel;

namespace Respawn.Accounts.Api;

/// <summary>
/// What the module does on a schedule rather than at each sign-in (<see cref="IAccountService.KeepUpAsync"/>):
/// every period, the expired sessions are deleted and every account is put back in the default group.
/// The app runs as one replica.
///
/// Nothing here can stop the app: a turn that fails says so and the next one tries again. A trouble
/// that lasts (no database yet) is said once, when it starts or changes, and once more when it is over.
/// A turn made while another caller is connecting to the database is skipped in silence; one that finds
/// the connection still under way a whole period later says so.
/// </summary>
internal sealed class AccountsUpkeep(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AccountsUpkeep> logger)
    : BackgroundService
{
    /// <summary>How often, once the first turn is made.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromHours(1);

    /// <summary>When the first turn comes after the app started: soon, as the Games schedules' first look,
    /// so that an app restarted more often than every period still makes its turns; not at once, which
    /// would race the first request to open and migrate the database.</summary>
    public static readonly TimeSpan FirstTurn = TimeSpan.FromMinutes(5);

    /// <summary>Why the last turn failed, to say it once and not at every turn.</summary>
    private string? _lastFailure;

    /// <summary>Whether the last turn was skipped because another caller was connecting.</summary>
    private bool _skippedBusy;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FirstTurn, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (timer.Period != Period)
                {
                    timer.Period = Period;
                }

                await TurnAsync(stoppingToken);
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
            logger.LogDebug("accounts upkeep: {Closed} expired sessions deleted", closed);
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
            logger.LogDebug("accounts upkeep: skipped a turn, the database is being connected to");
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
