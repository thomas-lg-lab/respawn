using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Respawn.Games.Api;
using Respawn.Testing;

namespace Respawn.Games.Tests.Support;

/// <summary>A wake no schedule hears. The tests run each schedule's turns by hand: a schedule woken by a
/// reading made on request would take the same turns at the same time. A test of the wake itself brings
/// the app's back with <see cref="Heard"/>.</summary>
internal sealed class NoWake : IScheduleWake, IPriceWake
{
    public Task Next { get; } = new TaskCompletionSource().Task;

    public void Wake()
    {
    }

    public static void Heard(IServiceCollection services) =>
        services
            .Replace(ServiceDescriptor.Singleton<IScheduleWake, ScheduleWake>())
            .Replace(ServiceDescriptor.Singleton<IPriceWake, PriceWake>());

#pragma warning disable CA2255 // the one place that reaches every app this project starts, wherever a test starts it from
    [ModuleInitializer]
    internal static void Everywhere() =>
        TestApp.Always = services => services
            .Replace(ServiceDescriptor.Singleton<IScheduleWake, NoWake>())
            .Replace(ServiceDescriptor.Singleton<IPriceWake, NoWake>());
#pragma warning restore CA2255
}
