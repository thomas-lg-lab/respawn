using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Respawn.SharedKernel;

namespace Respawn.Games.Api;

public static class GamesApi
{
    /// <summary>The rate-limit policy of the routes that give or take away an owner's own key. The
    /// host defines it.</summary>
    public const string OwnKeyRateLimit = "games-own-key";

    /// <summary>The rate-limit policy of the returns from Steam: a return the exchange accepts costs a
    /// question to Steam, asked from the instance's address. The host defines it.</summary>
    public const string SteamReturnRateLimit = "games-steam-return";

    /// <summary>The rate-limit policy of the covers: each one asked for costs the instance a question
    /// or more to a store, from its own address. The host defines it.</summary>
    public const string CoverRateLimit = "games-cover";

    /// <summary>Where the Steam link starts, and under it where Steam sends the browser back. Behind a
    /// reverse proxy the host gives these routes the address the instance is reached at, which the
    /// address Steam is told to come back to is built from.</summary>
    public const string SteamLinkPath = "/api/v1/linked-accounts/steam/link";

    /// <summary>What drives the Games module: its routes, the Steam link, and the schedules of the
    /// sync, of the yearly reviews, of the wishlists, of the covers' places, of the game data, of the stores' tags, of the instance's old answers and of the encryption key while it is changed. The host registers a <see cref="TimeProvider"/> and a session other routes are
    /// authorized with, and gives <see cref="SteamLinkPath"/> the instance's public address.</summary>
    public static IServiceCollection AddGamesApi(this IServiceCollection services)
    {
        // A scheme of its own, that opens no session: it only answers on the link's routes.
        services.AddAuthentication().AddSteam(SteamLink.Scheme, SteamLink.Configure);
        services.AddSingleton<IScheduleWake, ScheduleWake>();
        services.AddSingleton<IPriceWake, PriceWake>();
        services.AddHostedService<SyncScheduler>();
        services.AddHostedService<YearReviewScheduler>();
        services.AddHostedService<WishlistScheduler>();
        services.AddHostedService<PriceScheduler>();
        services.AddHostedService<CoverScheduler>();
        services.AddHostedService<GameDataScheduler>();
        services.AddHostedService<StoreTagScheduler>();
        services.AddHostedService<SnapshotRetentionScheduler>();
        services.AddHostedService<EncryptionKeyScheduler>();
        return services;
    }

    internal static ObjectResult Error(ApiError error) =>
        new(ErrorResponse.Of(error)) { StatusCode = error.Status };

    /// <summary>The refusal each error of the module answers.</summary>
    internal static ApiError Refusal(GamesError error) => error switch
    {
        GamesError.UnknownLinkedAccount => GamesErrors.UnknownLinkedAccount,
        GamesError.CrossSiteLink => GamesErrors.CrossSiteLink,
        GamesError.LinkedToAnotherAccount => GamesErrors.LinkedToAnotherAccount,
        GamesError.SyncInProgress => GamesErrors.SyncInProgress,
        GamesError.SyncTooSoon => GamesErrors.SyncTooSoon,
        GamesError.InvalidCredential => GamesErrors.InvalidCredential,
        GamesError.CredentialsUnavailable => GamesErrors.CredentialsUnavailable,
        GamesError.UnknownGame => GamesErrors.UnknownGame,
        GamesError.NoSuchCover => GamesErrors.NoSuchCover,
        GamesError.NotInLibrary => GamesErrors.NotInLibrary,
        GamesError.NotPlayed => GamesErrors.NotPlayed,
        GamesError.StillListed => GamesErrors.StillListed,
        GamesError.NotRemoved => GamesErrors.NotRemoved,
        GamesError.NotBack => GamesErrors.NotBack,
        GamesError.UnknownTimeZone => GamesErrors.UnknownTimeZone,
        GamesError.UnknownCountry => GamesErrors.UnknownCountry,
        GamesError.UnknownMember => GamesErrors.UnknownMember,
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };
}

/// <summary>A refusal of the module is an answer, not a failure: it becomes its error response here,
/// without going through the host's exception handler and its log. Set on the module's controllers.</summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class GamesRefusalsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is GamesException refusal)
        {
            if (refusal.Error == GamesError.SyncTooSoon)
            {
                // The longest the wait can be; a client that counts shorter is refused again.
                context.HttpContext.Response.Headers.RetryAfter =
                    ((int)SyncSchedule.ManualPause.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            context.Result = GamesApi.Error(GamesApi.Refusal(refusal.Error));
            context.ExceptionHandled = true;
        }
    }
}
