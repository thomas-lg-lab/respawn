using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Respawn.SharedKernel;

namespace Respawn.Games.Api;

/// <summary>How one turn ended, in the words the log says it with.</summary>
/// <param name="Done">What it brought, when that is worth a line.</param>
/// <param name="Trouble">Why the source could not be read, when it could not.</param>
internal sealed record Turn(string? Done = null, Trouble? Trouble = null);

/// <summary>Why a source could not be read: the kind of failure, and what happened. Never a secret.</summary>
internal sealed record Trouble(string Error, string? Detail);

/// <summary>
/// A schedule in this process: every period it asks what is due, and takes it one after the other: a
/// linked account, or a store whose games are to be asked about. What is due, and when, is the core's to
/// say; this only keeps the rhythm. The app runs as one replica.
///
/// Nothing here can stop the app: a turn that fails says so and the next one tries again. A trouble
/// that lasts (no database, a key refused, a turn that throws) is said once, when it starts or changes,
/// and once more when it is over; turns that throw the same way in one look are said in one line more.
/// A look made while the database's schemas are being migrated is skipped in silence:
/// it is no trouble. A migration still under way at the next look, a whole period later, is one.
/// </summary>
/// <param name="scopes">A scope per look and per turn, as a request would have.</param>
/// <param name="clock">The app's clock, which a test sets.</param>
/// <param name="logger">Where the schedule says what it did.</param>
/// <param name="period">How often it looks for what is due. The first look comes one period after the
/// app started.</param>
/// <param name="name">What its lines in the log start with.</param>
/// <param name="wake">What makes it look before its period is over, for a schedule that works from a
/// library: a reading made on request.</param>
internal abstract class DueScheduler<TKey>(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger logger, TimeSpan period, string name, IScheduleWake? wake = null) : BackgroundService
    where TKey : notnull
{
    /// <summary>The next wake, taken as the schedule is made: one that comes before its first wait is
    /// not lost.</summary>
    private readonly Task? _firstWake = wake?.Next;

    /// <summary>When a wake last made it look. A wake is heard once a period, and one that comes sooner
    /// is left to the next tick: readings asked for again and again never have a source asked more than
    /// twice what its rhythm allows.</summary>
    private DateTimeOffset? _wokenAt;

    /// <summary>Why the last look failed, to say it once and not at every turn.</summary>
    private string? _lastFailure;

    /// <summary>Whether the last look was skipped because the database's schemas were being migrated.</summary>
    private bool _skippedBusy;

    /// <summary>How long the trouble of one that is no longer due is remembered: one that went away for
    /// good (an account unlinked while failing) is forgotten, and one that comes back after so long has
    /// its trouble said again. Longer than any schedule waits before it tries again.</summary>
    internal static readonly TimeSpan ForgetAfter = TimeSpan.FromDays(7);

    /// <summary>Why each one's last turn failed, and when it was last due. Turns run one after the
    /// other: no lock.</summary>
    private readonly Dictionary<TKey, (Trouble Trouble, DateTimeOffset Due)> _failing = [];

    /// <summary>How many troubles are remembered, for the tests.</summary>
    internal int Remembered => _failing.Count;

    /// <summary>What is due, in the order to take it.</summary>
    protected abstract Task<IReadOnlyList<TKey>> DueAsync(IServiceProvider services, CancellationToken ct);

    /// <summary>One turn. Null when there was nothing to do after all.</summary>
    protected abstract Task<Turn?> RunAsync(IServiceProvider services, TKey key, CancellationToken ct);

    /// <summary>What a turn is about, as the log says it: "linked account ...".</summary>
    protected abstract string Subject(TKey key);

    /// <summary>How the log says that one whose last turn failed ended a turn again.</summary>
    protected virtual string Recovered => "is read again";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(period, clock);
        try
        {
            var tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
            var woken = _firstWake ?? Task.Delay(Timeout.Infinite, stoppingToken);
            while (true)
            {
                if (await Task.WhenAny(tick, woken) == tick)
                {
                    if (!await tick)
                    {
                        return;
                    }

                    tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
                }
                else
                {
                    // Awaited for the app stopping, which ends the wait of a schedule nothing wakes.
                    await woken;
                    woken = wake!.Next;
                    if (!Hears(clock.GetUtcNow()))
                    {
                        continue;
                    }
                }

                await RunDueAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }

    /// <summary>Whether a wake that comes at that moment makes it look, which it then remembers.</summary>
    internal bool Hears(DateTimeOffset now)
    {
        if (now - _wokenAt < period)
        {
            return false;
        }

        _wokenAt = now;
        return true;
    }

    /// <summary>One turn of the schedule: everything that is due, one after the other. Returns how
    /// many turns ended.</summary>
#pragma warning disable CA1031 // a turn that fails, whatever the reason, must not stop the schedule, nor the app
    internal async Task<int> RunDueAsync(CancellationToken ct)
    {
        IReadOnlyList<TKey> due;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            due = await DueAsync(scope.ServiceProvider, ct);
            Remember(due);
            if (_lastFailure is not null)
            {
                logger.LogInformation("{Schedule}: the schedule is back", name);
                _lastFailure = null;
            }

            _skippedBusy = false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (!_skippedBusy && DatabaseUnavailableException.OnlyBusy(ex))
        {
            // The database is connected to and its schemas are being migrated, which starts with the app.
            // Nothing is wrong, so nothing is said, and a trouble said before is neither repeated nor
            // declared over: the next look tells. If that one finds the migration still under way, it is
            // stuck, and the next catch says so.
            logger.LogDebug("{Schedule}: skipped a look, the database is being migrated", name);
            _skippedBusy = true;
            return 0;
        }
        catch (Exception ex)
        {
            _skippedBusy = DatabaseUnavailableException.OnlyBusy(ex);
            // Most often the database is not there yet.
            var reason = FirstLine(ex);
            if (reason != _lastFailure)
            {
                logger.LogWarning("{Schedule}: nothing can be scheduled for now: {Reason}", name, reason);
                _lastFailure = reason;
            }

            return 0;
        }

        var ended = 0;
        // The faults said in this look, and how many more turns had the same one.
        var faults = new Dictionary<Trouble, int>();
        foreach (var key in due)
        {
            try
            {
                // A scope each: one turn's trouble is not the next one's.
                await using var scope = scopes.CreateAsyncScope();
                if (await RunAsync(scope.ServiceProvider, key, ct) is not { } turn)
                {
                    continue;
                }

                ended++;
                Say(key, turn);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Fault(key, ex, faults);
            }
        }

        foreach (var (fault, more) in faults.Where(said => said.Value > 0))
        {
            logger.LogError(
                "{Schedule}: {More} more turns did not end, for the same reason: {Reason}; not said again while it lasts",
                name, more, fault.Detail);
        }

        return ended;
    }
#pragma warning restore CA1031

    /// <summary>Remembers when each one that failed was last due, and forgets those no longer due
    /// for <see cref="ForgetAfter"/>.</summary>
    private void Remember(IReadOnlyList<TKey> due)
    {
        if (_failing.Count == 0)
        {
            return;
        }

        var now = clock.GetUtcNow();
        foreach (var key in due)
        {
            if (_failing.TryGetValue(key, out var failing))
            {
                _failing[key] = failing with { Due = now };
            }
        }

        foreach (var key in _failing.Where(failing => failing.Value.Due < now - ForgetAfter).Select(failing => failing.Key).ToList())
        {
            _failing.Remove(key);
        }
    }

    /// <summary>A turn that threw: said with what it threw the first time, not again while it throws
    /// the same way, and counted with the others of this look that threw the same way.</summary>
    private void Fault(TKey key, Exception exception, Dictionary<Trouble, int> faults)
    {
        var fault = new Trouble(exception.GetType().FullName ?? exception.GetType().Name, FirstLine(exception));
        if (!Failing(key, fault))
        {
            return;
        }

        if (faults.TryGetValue(fault, out var more))
        {
            faults[fault] = more + 1;
            return;
        }

        faults[fault] = 0;
        logger.LogError(exception, "{Schedule}: the turn of {Subject} did not end; not said again while it lasts", name, Subject(key));
    }

    /// <summary>Remembers why that one's turn failed. True when it is new: not the trouble its last
    /// turn had.</summary>
    private bool Failing(TKey key, Trouble trouble)
    {
        var known = _failing.TryGetValue(key, out var failing) && failing.Trouble == trouble;
        _failing[key] = (trouble, clock.GetUtcNow());
        return !known;
    }

    private void Say(TKey key, Turn turn)
    {
        if (turn.Trouble is { } trouble)
        {
            if (Failing(key, trouble))
            {
                logger.LogWarning(
                    "{Schedule}: {Subject} could not be read ({Error}): {Detail}; not said again while it lasts",
                    name, Subject(key), trouble.Error, trouble.Detail);
            }
        }
        else if (_failing.Remove(key))
        {
            logger.LogInformation("{Schedule}: {Subject} {Recovered}", name, Subject(key), Recovered);
        }

        if (turn.Done is not null)
        {
            logger.LogInformation("{Schedule}: {Subject}: {Done}", name, Subject(key), turn.Done);
        }
    }

    private static string FirstLine(Exception exception)
    {
        var line = exception.Message.Split('\n', 2)[0].Trim();
        return line.Length > 0 ? line : exception.GetType().Name;
    }
}

/// <summary>A schedule whose turns are linked accounts, one after the other.</summary>
internal abstract class DueScheduler(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger logger, TimeSpan period, string name, IScheduleWake? wake = null)
    : DueScheduler<Guid>(scopes, clock, logger, period, name, wake)
{
    protected override string Subject(Guid key) => $"linked account {key}";
}
