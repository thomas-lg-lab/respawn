using Respawn.Accounts;
using Respawn.Games;
using Respawn.Games.Igdb;
using Respawn.Games.Infrastructure.Images;
using Respawn.Games.Ports;
using Respawn.Games.Steam;

namespace Respawn.Host.Configuration;

/// <summary>
/// Reads every setting once, before the app starts anything: one that cannot be read stops the start, with
/// a line that names it and nothing more. Left to the first request that needs it, a typo would start an
/// app that answers 500 on every sign-in, or not start it at all, depending on the setting.
///
/// Only what is written is checked. What is absent has a default, and a secret is read only to say
/// whether it can be one, never quoted: the app still starts with no database and no key.
/// </summary>
internal sealed class SettingsCheck(IServiceProvider services, ILogger<SettingsCheck> logger)
{
    /// <summary>Whether the app may start; when it may not, the log said why. Asked before the host starts:
    /// the web server reads the HTTP settings when it does, and would fail there first, without the line
    /// below.</summary>
    public bool Passes()
    {
        AccountOptions accounts;
        IImageStore images;
        GameDataOptions gameData;
        try
        {
            services.GetRequiredService<HttpSettings>();
            accounts = services.GetRequiredService<AccountOptions>();
            images = services.GetRequiredService<IImageStore>();
            gameData = services.GetRequiredService<GameDataOptions>();
            services.GetRequiredService<PriceOptions>();
        }
        catch (FormatException ex)
        {
            // The message names the setting and never quotes its value.
            logger.LogCritical("a setting cannot be read, the app does not start: {Reason}", ex.Message);
            return false;
        }

        if (!accounts.LocalSignIn && accounts.OidcProviders.Count == 0)
        {
            logger.LogCritical("local sign-in is off (RESPAWN_LOCAL_SIGN_IN) and no sign-in provider is configured (RESPAWN_OIDC_PROVIDERS): nobody could sign in, the app does not start");
            return false;
        }

        // Said once: where the covers come from, for whoever runs the instance.
        if (images is FileImageStore files)
        {
            try
            {
                files.Prepare();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogCritical("the data directory (RESPAWN_DATA_DIR) cannot be written, the app does not start: {Reason}", ex.Message);
                return false;
            }

            logger.LogInformation("covers are kept in the data directory {Directory}, fetched from their source the first time each is asked for", files.Directory);
        }
        else
        {
            logger.LogInformation("no data directory (RESPAWN_DATA_DIR): covers are not kept, each is fetched from its source when it is asked for");
        }

        // Said once too: a key or a credential given that cannot be one is never sent, and would otherwise
        // pass for none at all. Never quoted: it is a secret, if a wrong one.
        var configuration = services.GetRequiredService<IConfiguration>();
        if (RespawnSettings.Steam(configuration).Resolve() is { } steamKey && !SteamOptions.IsKey(steamKey))
        {
            logger.LogWarning("the Steam Web API key (RESPAWN_STEAM_API_KEY, or its file) is malformed, Steam's keys are letters and digits only: the instance reads with no key of its own");
        }

        // Whether the games are asked about of IGDB. Its client id and secret are read again at each
        // turn, so access given later is taken then, and not said.
        if (services.GetRequiredService<IGameDataSource>().HasAccess)
        {
            logger.LogInformation("IGDB is asked about the games, {GamesPerTurn} at most every few minutes", gameData.GamesPerTurn);
        }
        else if (RespawnSettings.Igdb(configuration).Resolve() is var (clientId, clientSecret)
            && !(IgdbOptions.IsCredential(clientId) && IgdbOptions.IsCredential(clientSecret)))
        {
            logger.LogWarning("the IGDB client id or secret (RESPAWN_IGDB_CLIENT_ID, RESPAWN_IGDB_CLIENT_SECRET, or their files) is malformed, Twitch's are letters and digits only: IGDB is not asked about the games");
        }
        else
        {
            logger.LogInformation("no IGDB client id and secret (RESPAWN_IGDB_CLIENT_ID, RESPAWN_IGDB_CLIENT_SECRET): IGDB is not asked about the games");
        }

        return true;
    }
}
