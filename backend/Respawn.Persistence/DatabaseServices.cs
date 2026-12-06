using Microsoft.Extensions.DependencyInjection;
using Respawn.SharedKernel;

namespace Respawn.Persistence;

public static class DatabaseServices
{
    /// <summary>The database every module shares, connected to and migrated in the background from the
    /// moment the host calls <see cref="IConnectionSource.Start"/> (every registered <see cref="ISchemaMigrator"/> runs
    /// then), never holding the start. The host says where the connection
    /// string comes from and registers a <see cref="TimeProvider"/>.</summary>
    public static IServiceCollection AddDatabase(
        this IServiceCollection services, Func<IServiceProvider, DatabaseOptions> options)
    {
        services.AddSingleton(options);
        services.AddSingleton<Database>();
        services.AddSingleton<IConnectionSource>(provider => provider.GetRequiredService<Database>());
        return services;
    }
}
