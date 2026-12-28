using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Respawn.Games.Ports;

namespace Respawn.Games.Steam;

public static class DependencyInjection
{
    /// <summary>The Steam connector, behind <see cref="ILibrarySource"/>, <see cref="IYearReviewSource"/>,
    /// <see cref="ICoverSource"/>, <see cref="IStoreTagSource"/> and <see cref="IWishlistSource"/>.
    /// Nothing is read here: the key is looked for when Steam is asked something. The host says where the
    /// key comes from and registers a <see cref="TimeProvider"/>.</summary>
    public static IServiceCollection AddSteamConnector(
        this IServiceCollection services, Func<IServiceProvider, SteamOptions> options)
    {
        services.AddSingleton(provider => new SteamClient(
            provider.GetRequiredService<IHttpClientFactory>(),
            () => options(provider),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ILibrarySource>(provider => new SteamLibrarySource(provider.GetRequiredService<SteamClient>()));
        services.AddSingleton<IYearReviewSource>(provider => new SteamYearReviewSource(provider.GetRequiredService<SteamClient>()));
        services.AddSingleton<ICoverSource>(provider => new SteamCoverSource(provider.GetRequiredService<SteamClient>()));
        services.AddSingleton<IStoreTagSource>(provider => new SteamTagSource(
            provider.GetRequiredService<SteamClient>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IWishlistSource>(provider => new SteamWishlistSource(
            provider.GetRequiredService<SteamClient>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IPriceSource>(provider => new SteamPriceSource(
            provider.GetRequiredService<SteamClient>(), provider.GetRequiredService<TimeProvider>()));

        // A client per use: the one that carries a key, and the three that never do.
        foreach (var (name, address, connections) in new[]
        {
            (SteamLibrarySource.HttpClientName, SteamLibrarySource.Api, int.MaxValue),
            (SteamCoverSource.StoreClientName, SteamLibrarySource.Api, int.MaxValue),
            (SteamPriceSource.ShopClientName, SteamPriceSource.Shop, int.MaxValue),
            (SteamCoverSource.ImagesClientName, SteamCoverSource.Images, SteamCoverSource.MaxConnections),
        })
        {
            services
                .AddHttpClient(name, client =>
                {
                    client.BaseAddress = address;
                    // The connector counts the time itself, the body included, and its size too.
                    client.Timeout = Timeout.InfiniteTimeSpan;
                })
                .ConfigurePrimaryHttpMessageHandler(() => Transport(connections));
        }

        return services;
    }

    /// <summary>How Steam is reached. The key travels in a header: an answer that sends elsewhere is
    /// not followed with it, and an image is taken from the host asked, never from another. A library
    /// is a long answer: it is asked compressed.</summary>
    /// <param name="connections">The most connections kept to one host at once.</param>
    internal static SocketsHttpHandler Transport(int connections = int.MaxValue) =>
        new() { AllowAutoRedirect = false, MaxConnectionsPerServer = connections, AutomaticDecompression = DecompressionMethods.All };
}
