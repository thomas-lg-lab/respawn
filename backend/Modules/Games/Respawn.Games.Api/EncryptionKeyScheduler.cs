using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Respawn.Games.Ports;

namespace Respawn.Games.Api;

/// <summary>
/// While the instance's encryption key is changed (a previous key is given beside it): every few minutes,
/// every key an owner gave that the previous encryption key sealed is sealed again with the current one
/// (<see cref="ICredentialService.ResealAsync"/>), whether its account is synced or not. Once a pass has
/// gone through, the log says, once, that the previous key can be taken away. A previous key that is not
/// one, and keys neither encryption key opens, are said once while they last. With no previous key
/// given, nothing is read and nothing is said.
/// </summary>
internal sealed class EncryptionKeyScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<EncryptionKeyScheduler> logger)
    : DueScheduler<string>(scopes, clock, logger, Period, "encryption key")
{
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(15);

    /// <summary>The one turn of the schedule: the keys given on the linked accounts.</summary>
    private const string Keys = "keys given on linked accounts";

    private static readonly IReadOnlyList<string> Due = [Keys];

    /// <summary>Whether the log said that the previous key can be taken away, since one was given.</summary>
    private bool _toldRemovable;

    protected override Task<IReadOnlyList<string>> DueAsync(IServiceProvider services, CancellationToken ct) =>
        Task.FromResult(Due);

    protected override async Task<Turn?> RunAsync(IServiceProvider services, string key, CancellationToken ct)
    {
        CredentialsResealed? pass;
        try
        {
            pass = await services.GetRequiredService<ICredentialService>().ResealAsync(ct);
        }
        catch (CredentialException ex)
        {
            return new Turn(Trouble: new Trouble("unusable encryption key", ex.Message));
        }

        if (pass is null)
        {
            // No previous key: the next one given is said again once it is done with.
            _toldRemovable = false;
            return new Turn();
        }

        var done = pass.Resealed > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{pass.Resealed} sealed again with the current encryption key")
            : null;
        if (!_toldRemovable)
        {
            _toldRemovable = true;
            done = (done is null ? "" : done + "; ")
                + "none is left that only the previous encryption key opens: RESPAWN_ENCRYPTION_KEY_PREVIOUS (or its file) can be removed";
        }

        var trouble = pass.Unreadable > 0
            ? new Trouble(
                "neither encryption key opens them",
                string.Create(CultureInfo.InvariantCulture, $"{pass.Unreadable} cannot be read: their owners have to give them again"))
            : null;
        return new Turn(done, trouble);
    }

    protected override string Subject(string key) => key;
}
