using Respawn.SharedKernel;

namespace Respawn.Games.Api;

/// <summary>Every refusal the Games module answers, declared once (the README's table of codes is checked
/// against them).</summary>
internal static class GamesErrors
{
    public static readonly ApiError UnknownLinkedAccount = new(404, "unknown_linked_account", "No such linked account.");
    public static readonly ApiError CrossSiteLink = new(403, "cross_site_request", "This request comes from another site.");
    public static readonly ApiError LinkedToAnotherAccount = new(409, "linked_to_another_account", "This store account is linked to another account of this instance.");
    public static readonly ApiError SyncInProgress = new(409, "sync_in_progress", "This store account is being read right now.");
    public static readonly ApiError SyncTooSoon = new(429, "too_many_requests", "This store account was read a moment ago. Wait a minute and try again.");
    /// <summary>400, where a value refused is a 422 (AGENTS.md): answered so since v1, which a change of status would break.</summary>
    public static readonly ApiError InvalidCredential = new(400, "invalid_key", "This is not a key of this store.");
    public static readonly ApiError CredentialsUnavailable = new(503, "keys_unavailable", "This instance cannot keep a key: it has no encryption key.");
    public static readonly ApiError UnknownGame = new(404, "unknown_game", "No such game.");
    public static readonly ApiError NoCover = new(404, "no_cover", "This game has no cover.");
    public static readonly ApiError NoHero = new(404, "no_hero", "This game has no wide image.");
    public static readonly ApiError NoSuchCover = new(409, "no_such_cover", "This game has no cover from that source.");
    public static readonly ApiError NotInLibrary = new(404, "not_in_library", "This game is not in the library.");
    public static readonly ApiError NotPlayed = new(409, "not_played", "This game was never played.");
    public static readonly ApiError StillListed = new(409, "still_listed", "This game is still listed by its store.");
    public static readonly ApiError NotRemoved = new(404, "not_removed", "This game was not taken out of the library.");
    public static readonly ApiError NotBack = new(409, "not_back", "No store lists this game again.");
    /// <summary>400, where a value refused is a 422 (AGENTS.md): answered so since v1, which a change of status would break.</summary>
    public static readonly ApiError UnknownTimeZone = new(400, "unknown_time_zone", "This is not a time zone this instance knows.");
    public static readonly ApiError UnknownCountry = new(422, "unknown_country", "This is not a country this instance knows.");
    public static readonly ApiError UnknownMember = new(404, "unknown_member", "No member shares a library with you by that id.");
    public static readonly ApiError CoverUnavailable = new(503, "cover_unavailable", "The cover cannot be fetched for now.");
    public static readonly ApiError HeroUnavailable = new(503, "hero_unavailable", "The wide image cannot be fetched for now.");
}
