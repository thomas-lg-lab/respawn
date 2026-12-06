using Respawn.SharedKernel;

namespace Respawn.Host.Configuration;

/// <summary>Starts the first attempt to connect to the database and migrate its schemas as the app starts,
/// in the background: by the time the first visitor comes, an upgrade's migration is most often done. The
/// start never waits for it, and a database that is not there yet is no trouble here: the attempt says it,
/// and the next one is started by a request or a readiness check.</summary>
internal sealed class DatabaseStart(IConnectionSource database) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        database.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
