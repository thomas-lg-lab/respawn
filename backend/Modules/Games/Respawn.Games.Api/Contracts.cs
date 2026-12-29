using System.ComponentModel.DataAnnotations;

namespace Respawn.Games.Api;

// The bodies of the public API, version 1. Property names are written in snake_case on the wire.

/// <param name="Total">How many games the library has, whatever part of it this answer holds.</param>
/// <param name="Offset">How many games come before the first of this answer, in the order asked.</param>
/// <param name="Limit">The most games this answer could hold.</param>
/// <param name="Games">The games, one item each.</param>
public sealed record LibraryResponse(int Total, int Offset, int Limit, IReadOnlyList<LibraryGameResponse> Games);

/// <param name="GameId">The game, whatever the store.</param>
/// <param name="Name">The game's name; null while no source has named it.</param>
/// <param name="PlaytimeSeconds">The total played, added up over its entries; null when no store ever said.</param>
/// <param name="RecentPlaytimeSeconds">What was played lately, added up over its entries, each over the
/// window its store counts (Steam: the last two weeks); null when no store says, or what each said is
/// older than its window.</param>
/// <param name="LastPlayedAt">Null when no store says, or the game was never launched.</param>
/// <param name="Entries">The ways the game is owned: one per store entry and linked account, at least one.</param>
/// <param name="CoverSource">The source of the cover the account chose for the game, to ask for in the
/// cover's source parameter; null while it chose none, and the game's own cover is shown.</param>
/// <param name="Genres">The game's genres, as IGDB names them (English); empty while IGDB says none.</param>
/// <param name="Themes">The game's themes, likewise.</param>
/// <param name="NormallySeconds">How long players say it takes at a normal pace, as IGDB says it; null
/// while it says none.</param>
/// <param name="StoreTags">The tags its stores' players gave it, as keys (<c>steam:1628</c>), the heaviest
/// first, each once; empty while no store gave any. Their names are those of <c>GET /api/v1/store-tags</c>.</param>
/// <param name="Status">The game's status for the account; null while it has none.</param>
/// <param name="EndlessSince">When the account said the game has no end to reach; null while it did not.</param>
/// <param name="NotFinished">The account's last answer that the game, offered as maybe finished, is not;
/// null while it gave none.</param>
/// <param name="FavouriteSince">When the account said the game is a favourite; null while it did not.</param>
public sealed record LibraryGameResponse(
    Guid GameId,
    string? Name,
    long? PlaytimeSeconds,
    long? RecentPlaytimeSeconds,
    DateTimeOffset? LastPlayedAt,
    IReadOnlyList<LibraryEntryResponse> Entries,
    string? CoverSource,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Themes,
    int? NormallySeconds,
    IReadOnlyList<string> StoreTags,
    GameStatusResponse? Status,
    DateTimeOffset? EndlessSince,
    NotFinishedResponse? NotFinished,
    DateTimeOffset? FavouriteSince)
{
    public static LibraryGameResponse From(OwnedGame game) =>
        new(
            game.GameId,
            game.Name,
            Seconds.Of(game.Playtime),
            Seconds.Of(game.RecentPlaytime),
            game.LastPlayedAt,
            [.. game.Entries.Select(LibraryEntryResponse.From)],
            game.CoverSource,
            game.Genres ?? [],
            game.Themes ?? [],
            game.NormallySeconds,
            game.StoreTags ?? [],
            GameStatusResponse.From(game.Standing?.Status),
            game.Standing?.EndlessSince,
            NotFinishedResponse.From(game.Standing?.NotFinished),
            game.Standing?.FavouriteSince);
}

/// <param name="Tags">Every tag a store gave a game of the instance and named, in no order.</param>
public sealed record StoreTagsResponse(IReadOnlyList<StoreTagResponse> Tags)
{
    public static StoreTagsResponse From(IReadOnlyList<NamedStoreTag> tags) => new([.. tags.Select(StoreTagResponse.From)]);
}

/// <param name="Key">The tag, as the games carry it (<c>steam:1628</c>).</param>
/// <param name="Names">Its name as its store gives it, by language (<c>en</c>, <c>fr</c>); a language the
/// store gave no name in is left out.</param>
public sealed record StoreTagResponse(string Key, IReadOnlyDictionary<string, string> Names)
{
    public static StoreTagResponse From(NamedStoreTag tag) => new(tag.Key, tag.Names);
}

/// <param name="StoreEntryId">The game as its store knows it. With <paramref name="LinkedAccountId"/>, unique in a library.</param>
/// <param name="LinkedAccountId">The store account it is owned through.</param>
/// <param name="Source">The store.</param>
/// <param name="ExternalId">The game's id in that store.</param>
/// <param name="PlaytimeSeconds">The total played, as the store counts it; null when it never said.</param>
/// <param name="RecentPlaytimeSeconds">What was played lately, as the store's latest answer said it; null when it did not
/// say, or that answer is older than the window the store counts over (Steam: two weeks).</param>
/// <param name="LastPlayedAt">Null when the store does not say, or the game was never launched.</param>
/// <param name="FirstSeenAt">The date of the earliest answer of the store that listed it.</param>
/// <param name="AsOf">The date of the latest answer of the store that listed it: how fresh the rest is.</param>
/// <param name="MissingSince">The date of the earliest complete answer of the store that left it out, when
/// none has listed it since: a refund, a share that ended, a free weekend over, or an answer cut short.
/// The game stays in the library; null while the store lists it.</param>
public sealed record LibraryEntryResponse(
    Guid StoreEntryId,
    Guid LinkedAccountId,
    string Source,
    string ExternalId,
    long? PlaytimeSeconds,
    long? RecentPlaytimeSeconds,
    DateTimeOffset? LastPlayedAt,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset AsOf,
    DateTimeOffset? MissingSince)
{
    public static LibraryEntryResponse From(OwnedEntry entry) =>
        new(
            entry.StoreEntryId,
            entry.LinkedAccountId,
            entry.Source,
            entry.ExternalId,
            Seconds.Of(entry.Playtime),
            Seconds.Of(entry.RecentPlaytime),
            entry.LastPlayedAt,
            entry.FirstSeenAt,
            entry.AsOf,
            entry.MissingSince);
}

/// <param name="Accounts">The store accounts linked to the signed-in account, the earliest link first.</param>
/// <param name="AnsweredAt">When the API answered, on its own clock: the moment the other dates of the answer
/// are to be compared with (how long ago an account was linked), whatever the client's clock says.</param>
/// <param name="AwaitingDetails">A marker of the details the schedules apart from the sync add to the library
/// list (IGDB's data, the store's tags): how many of those questions about the signed-in account's games are
/// still unanswered. It goes down as they are first answered; a client that sees it change knows its library
/// may have gained details without a sync. It need not reach zero: without an IGDB token, IGDB is never asked.</param>
public sealed record LinkedAccountsResponse(IReadOnlyList<LinkedAccountResponse> Accounts, DateTimeOffset AnsweredAt, int AwaitingDetails);

/// <param name="Id">The link. A library entry names it as its linked_account_id.</param>
/// <param name="Source">The store.</param>
/// <param name="ExternalId">The account's id in that store (Steam: the SteamID).</param>
/// <param name="DisplayName">The account's name in that store; null while the store was not asked.</param>
/// <param name="LinkedAt">When it was linked.</param>
/// <param name="HasOwnKey">Whether its owner gave their own key of the store on it, which every sync then
/// reads it with. The key itself is never answered.</param>
/// <param name="Sync">Where the reading of its library stands.</param>
public sealed record LinkedAccountResponse(
    Guid Id, string Source, string ExternalId, string? DisplayName, DateTimeOffset LinkedAt, bool HasOwnKey, SyncStateResponse Sync)
{
    public static LinkedAccountResponse From(LinkedAccount account, SyncState sync) =>
        new(
            account.Id,
            account.Source,
            account.ExternalId,
            account.DisplayName,
            account.LinkedAt,
            account.HasCredential,
            SyncStateResponse.From(sync));
}

/// <param name="Key">The owner's own key of the store (Steam: a Steam Web API key, letters and digits).</param>
public sealed class OwnKeyRequest
{
    [Required, StringLength(256)]
    public string Key { get; init; } = "";
}

/// <param name="Running">It is being read right now, every day's reading or one asked for.</param>
/// <param name="Last">The last sync that ended, whatever its outcome; null while none did. A failed one
/// says why in its error. A sync on its way is not one yet: while running, this is the one before.</param>
/// <param name="LastSucceededAt">When the last sync that recorded a library ended: how fresh the
/// library is. A sync whose outcome is nothing_visible is not one. Null while none did.</param>
public sealed record SyncStateResponse(bool Running, SyncRunResponse? Last, DateTimeOffset? LastSucceededAt)
{
    public static SyncStateResponse From(SyncState state) =>
        new(state.Running, state.Last is { } last ? SyncRunResponse.From(last) : null, state.LastSucceededAt);
}

/// <summary>Counted over the same games as the library, those flagged as missing included. What needs a
/// history (a year, a streak) is not here.</summary>
/// <param name="Games">The games, each once however many entries it is owned through.</param>
/// <param name="Launched">The games a store says were played: some playtime, or a last session.</param>
/// <param name="NeverLaunched">The others: no store says they were ever played.</param>
/// <param name="Missing">The games every entry of which is flagged as missing.</param>
/// <param name="PlaytimeSeconds">The total played; null while no store said.</param>
/// <param name="RecentPlaytimeSeconds">What was played lately, each store over its own window (Steam:
/// the last two weeks), from the readings younger than that window; null while none said.</param>
/// <param name="RecentlyPlayed">The games with some recent playtime.</param>
/// <param name="TrackingSince">The date of the earliest reading that listed one of the games: the
/// library's history starts there. Null while no reading listed any.</param>
public sealed record LibraryStatsResponse(
    int Games,
    int Launched,
    int NeverLaunched,
    int Missing,
    long? PlaytimeSeconds,
    long? RecentPlaytimeSeconds,
    int RecentlyPlayed,
    DateTimeOffset? TrackingSince)
{
    public static LibraryStatsResponse From(LibraryStats stats) =>
        new(
            stats.Games,
            stats.Launched,
            stats.NeverLaunched,
            stats.Missing,
            Seconds.Of(stats.Playtime),
            Seconds.Of(stats.RecentPlaytime),
            stats.RecentlyPlayed,
            stats.TrackingSince);
}

/// <summary>What was played day by day since the library is read. A store gives totals and no history:
/// a day's time is the growth of those totals between two readings in a row, so the total a game had
/// at its first reading is not here, and with one reading a day the time may have been played the day
/// before the date it is counted on.</summary>
/// <param name="TrackingSince">The same date as in the library's figures: the history starts there.
/// Null while no reading listed a game.</param>
/// <param name="Days">The days something was played, the earliest first. A day with nothing is left out.</param>
public sealed record LibraryHistoryResponse(DateTimeOffset? TrackingSince, IReadOnlyList<HistoryDayResponse> Days)
{
    public static LibraryHistoryResponse From(LibraryHistory history) =>
        new(history.TrackingSince, [.. history.Days.Select(HistoryDayResponse.From)]);
}

/// <param name="Date">The day, in the account's time zone (UTC while it has none), the time was played on.</param>
/// <param name="Games">The games played that day, at least one, the most played first.</param>
public sealed record HistoryDayResponse(DateOnly Date, IReadOnlyList<HistoryGameResponse> Games)
{
    public static HistoryDayResponse From(HistoryDay day) =>
        new(day.Date, [.. day.Games.Select(game => new HistoryGameResponse(game.GameId, (long)game.Playtime.TotalSeconds))]);
}

/// <param name="GameId">The game, as the library names it.</param>
/// <param name="Seconds">What was played of it that day, added up over its entries; more than zero.</param>
public sealed record HistoryGameResponse(Guid GameId, long Seconds);

/// <summary>What was played year by year, the earliest first.</summary>
/// <param name="Years">The years something could be counted for: those a review covers, then each year
/// from the first reading to today. Empty while nothing was read.</param>
public sealed record LibraryYearsResponse(IReadOnlyList<YearResponse> Years)
{
    public static LibraryYearsResponse From(IReadOnlyList<PlayedYear> years) =>
        new([.. years.Select(YearResponse.From)]);
}

/// <param name="Year">The calendar year, in the account's time zone (UTC while it has none).</param>
/// <param name="Seconds">What was played from first_day to last_day.</param>
/// <param name="Source">review: the store's review of the year, every month of it, every game played,
/// owned or not. readings: the growth of the library's totals between two daily readings, from the first
/// reading on; what a game's total was at its first reading is not in it.</param>
/// <param name="FirstDay">The first day counted.</param>
/// <param name="LastDay">The last day counted: the year's last, or today.</param>
/// <param name="Whole">True when first_day and last_day are the year's first and last days.</param>
public sealed record YearResponse(
    int Year, long Seconds, [property: AllowedValues(YearWords.Review, YearWords.Readings)] string Source, DateOnly FirstDay, DateOnly LastDay, bool Whole)
{
    public static YearResponse From(PlayedYear year) =>
        new(
            year.Year,
            (long)year.Playtime.TotalSeconds,
            YearWords.Of(year.Source),
            year.From,
            year.To,
            year.Whole);
}

/// <summary>One game, as the signed-in account sees it: the catalogue's record and what the account
/// owns of it.</summary>
/// <param name="GameId">The game, whatever the store.</param>
/// <param name="Name">The game's name; null while no source has named it.</param>
/// <param name="Stores">The game as each store knows it, whoever owns it.</param>
/// <param name="PlaytimeSeconds">The total played, added up over its entries; null when no store ever said,
/// or the game is not in the library.</param>
/// <param name="RecentPlaytimeSeconds">What was played lately, as in the library; null when no store says.</param>
/// <param name="LastPlayedAt">Null when no store says, or the game was never launched.</param>
/// <param name="Entries">The ways the account owns the game, as in the library: one per store entry and
/// linked account, each with its own playtime and missing_since. Empty when the game is not in the library.</param>
/// <param name="Rank">Where the game stands among the games launched; null when it was never launched.</param>
/// <param name="Removed">What the account took out of its library of this game, as the removed games
/// give it; null when nothing was.</param>
/// <param name="GameData">What the game database (IGDB) says of the game, when it knows it; null
/// otherwise, or while it was not asked.</param>
/// <param name="Covers">The sources the game has a cover from, and the one the account chose.</param>
/// <param name="HasHero">Whether a source has a wide image for the top of the game's page, to ask of
/// /api/v1/games/{id}/hero: a store's library hero, or the game database's artwork.</param>
/// <param name="Status">The game's status for the account, in its library or not; null while it has none.</param>
/// <param name="EndlessSince">When the account said the game has no end to reach; null while it did not.</param>
/// <param name="NotFinished">The account's last answer that the game, offered as maybe finished, is not;
/// null while it gave none.</param>
/// <param name="FavouriteSince">When the account said the game is a favourite; null while it did not.</param>
public sealed record GameResponse(
    Guid GameId,
    string? Name,
    IReadOnlyList<GameStoreResponse> Stores,
    long? PlaytimeSeconds,
    long? RecentPlaytimeSeconds,
    DateTimeOffset? LastPlayedAt,
    IReadOnlyList<LibraryEntryResponse> Entries,
    GameRankResponse? Rank,
    RemovedGameResponse? Removed,
    GameDataResponse? GameData,
    GameCoversResponse Covers,
    bool HasHero,
    GameStatusResponse? Status,
    DateTimeOffset? EndlessSince,
    NotFinishedResponse? NotFinished,
    DateTimeOffset? FavouriteSince)
{
    public static GameResponse From(GameView view) =>
        new(
            view.Game.Id,
            view.Game.Name,
            [.. view.Game.Stores.Select(GameStoreResponse.From)],
            Seconds.Of(view.Owned?.Playtime),
            Seconds.Of(view.Owned?.RecentPlaytime),
            view.Owned?.LastPlayedAt,
            [.. (view.Owned?.Entries ?? []).Select(LibraryEntryResponse.From)],
            view.Rank is { } rank ? new GameRankResponse(rank.Position, rank.Launched) : null,
            view.Removed is { } removed ? RemovedGameResponse.From(removed) : null,
            view.GameData is { } said ? GameDataResponse.From(said) : null,
            GameCoversResponse.From(view.Covers),
            view.HasHero,
            GameStatusResponse.From(view.Standing?.Status),
            view.Standing?.EndlessSince,
            NotFinishedResponse.From(view.Standing?.NotFinished),
            view.Standing?.FavouriteSince);
}

/// <summary>What the game database says of a game, in its own words (IGDB: English).</summary>
/// <param name="Source">The game database: igdb.</param>
/// <param name="Url">The game's page there, for a person to follow; null when the database gave none.</param>
/// <param name="Genres">Its genres, in the database's order; empty when it gave none.</param>
/// <param name="Themes">Its themes, likewise.</param>
/// <param name="Summary">What the game is about; null when the database says nothing.</param>
/// <param name="TimeToBeat">How long players say it takes; null when none said.</param>
/// <param name="ReleasedOn">The day the game first came out, anywhere (IGDB dates it in UTC); null when
/// the database does not say.</param>
/// <param name="Similar">The games of the account's library the database lists as close to this one, in
/// its order, four at most; empty when it lists none the account has.</param>
public sealed record GameDataResponse(
    string Source,
    string? Url,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Themes,
    string? Summary,
    TimeToBeatResponse? TimeToBeat,
    DateOnly? ReleasedOn,
    IReadOnlyList<SimilarGameResponse> Similar)
{
    public static GameDataResponse From(GameDataSaid said) =>
        new(
            said.Source,
            said.Url,
            said.Genres,
            said.Themes,
            said.Summary,
            said.TimeToBeat is { } time
                ? new TimeToBeatResponse(time.Hastily, time.Normally, time.Completely, time.Count)
                : null,
            said.ReleasedOn,
            [.. said.Similar.Select(SimilarGameResponse.From)]);
}

/// <summary>A game of the account's library close to the one shown, as its row there says it.</summary>
/// <param name="GameId">The game, as the library has it.</param>
/// <param name="Name">Null when no source has named it.</param>
/// <param name="PlaytimeSeconds">As in the library: null when no store says.</param>
/// <param name="LastPlayedAt">As in the library: null when no store says, or it was never launched.</param>
/// <param name="CoverSource">As in the library: the cover the account chose, null for the game's own.</param>
/// <param name="NormallySeconds">How long players say it takes at a normal pace; null when none said.</param>
public sealed record SimilarGameResponse(
    Guid GameId,
    string? Name,
    long? PlaytimeSeconds,
    DateTimeOffset? LastPlayedAt,
    string? CoverSource,
    int? NormallySeconds)
{
    public static SimilarGameResponse From(SimilarGame similar) =>
        new(
            similar.Game.GameId,
            similar.Game.Name,
            Seconds.Of(similar.Game.Playtime),
            similar.Game.LastPlayedAt,
            similar.Game.CoverSource,
            similar.NormallySeconds);
}

/// <summary>How long the players who said so took to finish a game, in seconds. Each is null when
/// nobody said.</summary>
/// <param name="HastilySeconds">Going straight to the end.</param>
/// <param name="NormallySeconds">At a usual pace, the main story and some of the rest.</param>
/// <param name="CompletelySeconds">Doing everything the game holds.</param>
/// <param name="Count">How many players the figures rest on; null when the database did not say.</param>
public sealed record TimeToBeatResponse(int? HastilySeconds, int? NormallySeconds, int? CompletelySeconds, int? Count);

/// <summary>A game's covers, as the signed-in account sees them.</summary>
/// <param name="Sources">The sources the game has a cover from (steam, igdb): the stores that said where
/// theirs is, then IGDB when it has one. The first is the game's own cover, shown to whoever chose
/// none: once the instance keeps it, the source of the one it shows. Empty when none has.</param>
/// <param name="Chosen">The source the account chose, one of the others; null while it chose none,
/// or what it chose is gone.</param>
public sealed record GameCoversResponse(IReadOnlyList<string> Sources, string? Chosen)
{
    public static GameCoversResponse From(GameCovers covers) => new(covers.Sources, covers.Chosen);
}

/// <param name="TimeZone">The IANA name of the time zone, Europe/Paris; null while the account has none, and its
/// days are UTC's.</param>
public sealed record TimeZoneResponse(string? TimeZone);

/// <param name="TimeZone">The IANA name of the time zone (Europe/Paris), as a browser gives it
/// (Intl.DateTimeFormat().resolvedOptions().timeZone).</param>
public sealed class TimeZoneRequest
{
    [Required, StringLength(Limits.TimeZone)]
    public string TimeZone { get; init; } = "";
}

/// <param name="Source">The source of the cover to show: one of the game's covers' sources (steam, igdb).</param>
public sealed class CoverChoiceRequest
{
    [Required, StringLength(Limits.Source)]
    public string Source { get; init; } = "";
}

/// <summary>A game's status for the signed-in account.</summary>
/// <param name="Value">to_play, playing, paused, finished or dropped.</param>
/// <param name="SetBy">hand: the account set it, and it stays until the account takes it away, whatever
/// it plays. play: its sessions give it while none was set, worked out at each request: playing while the
/// last session is less than 30 days old, paused after; a game never launched, or whose store never said
/// when it was last played, has none.</param>
/// <param name="Since">By hand, the moment it was chosen, the same status chosen again keeping its date.
/// From play, the last session for playing, 30 days after it for paused.</param>
public sealed record GameStatusResponse(
    [property: AllowedValues(StatusWords.ToPlay, StatusWords.Playing, StatusWords.Paused, StatusWords.Finished, StatusWords.Dropped)]
    string Value,
    [property: AllowedValues(StatusWords.Hand, StatusWords.Play)] string SetBy,
    DateTimeOffset Since)
{
    public static GameStatusResponse? From(StatusSet? status) =>
        status is { } set ? new(StatusWords.Of(set.Status), StatusWords.Of(set.Origin), set.Since) : null;
}

/// <summary>What the signed-in account says of a game: its status, whether it has no end, and whether it is a
/// favourite.</summary>
/// <param name="Status">Null while the game has none.</param>
/// <param name="EndlessSince">When the account said the game has no end to reach (a sandbox, a game played
/// on and on): it is then never offered as one that may be finished. Null while it did not.</param>
/// <param name="NotFinished">The account's last answer that the game, offered as maybe finished, is not;
/// null while it gave none.</param>
/// <param name="FavouriteSince">When the account said the game is a favourite (a "coup de cœur"), whatever its
/// status; null while it did not.</param>
public sealed record GameStandingResponse(
    GameStatusResponse? Status, DateTimeOffset? EndlessSince, NotFinishedResponse? NotFinished, DateTimeOffset? FavouriteSince)
{
    public static GameStandingResponse From(GameStanding standing) =>
        new(
            GameStatusResponse.From(standing.Status),
            standing.EndlessSince,
            NotFinishedResponse.From(standing.NotFinished),
            standing.FavouriteSince);
}

/// <summary>An answer that a game offered as maybe finished is not.</summary>
/// <param name="PlaytimeSeconds">The time the game had been played when the answer was given: it is offered
/// again once played half as long again.</param>
/// <param name="At">When the answer was given.</param>
public sealed record NotFinishedResponse(long PlaytimeSeconds, DateTimeOffset At)
{
    public static NotFinishedResponse? From(NotFinishedAnswer? answer) =>
        answer is { } said ? new((long)said.Playtime.TotalSeconds, said.At) : null;
}

/// <param name="Total">How many games are proposed in all, whatever part of them this answer holds.</param>
/// <param name="Offset">How many proposals come before the first of this answer.</param>
/// <param name="Limit">The most proposals this answer could hold.</param>
/// <param name="SetAside">How many games of the library are set aside today, left out of the proposals.</param>
/// <param name="Games">The proposals, the best first.</param>
/// <param name="Wish">What <c>q</c> was understood as; null without one.</param>
public sealed record NextGamesResponse(
    int Total, int Offset, int Limit, int SetAside, IReadOnlyList<NextGameResponse> Games, WishResponse? Wish = null);

/// <param name="Understood">The words understood, in the order they were written, each said once.</param>
/// <param name="Unknown">The words neither the library nor the everyday words know, as they were written: they
/// keep no game out.</param>
public sealed record WishResponse(IReadOnlyList<WishTermResponse> Understood, IReadOnlyList<string> Unknown)
{
    public static WishResponse From(Wish wish) =>
        new([.. wish.Understood.Select(WishTermResponse.From)], wish.Unknown);
}

/// <param name="Words">The words, as they were written.</param>
/// <param name="Features">What they ask a game to be made of, any of them: a tag by its key, or a genre or a theme
/// by its name, as in a reason. Empty when they say a length alone, or ask for what no game of the library is made
/// of: no game answers them then.</param>
/// <param name="Length">The length they ask for (short, medium or long); null when they say none.</param>
public sealed record WishTermResponse(
    string Words,
    IReadOnlyList<WishFeatureResponse> Features,
    [property: AllowedValues(NextGameWords.Short, NextGameWords.Medium, NextGameWords.Long, null)] string? Length)
{
    public static WishTermResponse From(WishTerm term) =>
        new(
            term.Words,
            [.. term.Features.Select(feature => new WishFeatureResponse(NextGameWords.Of(feature.Kind), feature.Key))],
            term.Length is { } length ? NextGameWords.Of(length) : null);
}

/// <param name="Kind">store_tag, genre or theme, as in a reason.</param>
/// <param name="Key">The tag's key, or the genre's or theme's name.</param>
public sealed record WishFeatureResponse(
    [property: AllowedValues(NextGameWords.StoreTag, NextGameWords.Genre, NextGameWords.Theme)] string Kind,
    string Key);

/// <param name="Game">The game, as in the library.</param>
/// <param name="Kind">never: never launched. to_play: set to play by hand. paused: paused, or played with no last
/// session its store dates, and played less than its normal duration (or IGDB gives none).</param>
/// <param name="Score">How close the game is to the account's taste, about 0 to 1: only the order means
/// something, and it changes with the library.</param>
/// <param name="Reason">Why it is proposed.</param>
public sealed record NextGameResponse(
    LibraryGameResponse Game,
    [property: AllowedValues(NextGameWords.Never, NextGameWords.ToPlay, NextGameWords.Paused)] string Kind,
    double Score,
    NextGameReasonResponse Reason)
{
    public static NextGameResponse From(NextGame next) =>
        new(
            LibraryGameResponse.From(next.Game),
            NextGameWords.Of(next.Kind),
            Math.Round(next.Score, 4),
            new NextGameReasonResponse(
                [.. next.Reason.Features.Select(ReasonFeatureResponse.From)],
                [.. next.Reason.Like.Select(LikeGameResponse.From)]));
}

/// <param name="Features">What the game shares with the taste that weighs most in its score, the heaviest
/// first: three at most.</param>
/// <param name="Like">The games played that are closest to it and weigh most in the taste: two at most, none
/// when no game played is close.</param>
public sealed record NextGameReasonResponse(IReadOnlyList<ReasonFeatureResponse> Features, IReadOnlyList<LikeGameResponse> Like);

/// <param name="Kind">store_tag: a tag of its store's players, whose key is named by
/// <c>GET /api/v1/store-tags</c>. genre or theme: as IGDB names it (English).</param>
/// <param name="Key">The tag's key (<c>steam:1628</c>), or the genre's or theme's name.</param>
/// <param name="Share">Its share of what the game has in common with the taste, between 0 and 1.</param>
public sealed record ReasonFeatureResponse(
    [property: AllowedValues(NextGameWords.StoreTag, NextGameWords.Genre, NextGameWords.Theme)] string Kind,
    string Key,
    double Share)
{
    public static ReasonFeatureResponse From(ReasonFeature feature) =>
        new(NextGameWords.Of(feature.Feature.Kind), feature.Feature.Key, Math.Round(feature.Share, 4));
}

/// <param name="GameId">A game of the library the account played.</param>
/// <param name="Name">Its name; null while no source has named it.</param>
/// <param name="PlaytimeSeconds">The total played; null when no store said.</param>
public sealed record LikeGameResponse(Guid GameId, string? Name, long? PlaytimeSeconds)
{
    public static LikeGameResponse From(LikeGame game) => new(game.GameId, game.Name, Seconds.Of(game.Playtime));
}

/// <param name="Games">The games set aside in the last 30 days that would be proposed otherwise, the last set aside first.</param>
public sealed record SetAsideResponse(IReadOnlyList<SetAsideGameResponse> Games);

/// <param name="Game">The game, as in the library.</param>
/// <param name="SetAt">When it was set aside.</param>
/// <param name="Until">When it may be proposed again, if it is still close to the taste.</param>
public sealed record SetAsideGameResponse(LibraryGameResponse Game, DateTimeOffset SetAt, DateTimeOffset Until)
{
    public static SetAsideGameResponse From(SetAsideGame aside) =>
        new(LibraryGameResponse.From(aside.Game), aside.At, aside.Until);
}

/// <summary>The words of the next games on the wire.</summary>
public static class NextGameWords
{
    public const string Never = "never";
    public const string ToPlay = "to_play";
    public const string Paused = "paused";
    public const string Short = "short";
    public const string Medium = "medium";
    public const string Long = "long";
    public const string Unknown = "unknown";
    public const string StoreTag = "store_tag";
    public const string Genre = "genre";
    public const string Theme = "theme";

    public static string Of(NextGameKind kind) => kind switch
    {
        NextGameKind.Never => Never,
        NextGameKind.ToPlay => ToPlay,
        NextGameKind.Paused => Paused,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>A kind as the query says it, already checked.</summary>
    public static NextGameKind ParseKind(string kind) => kind switch
    {
        Never => NextGameKind.Never,
        ToPlay => NextGameKind.ToPlay,
        Paused => NextGameKind.Paused,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>A length as the query says it, already checked.</summary>
    public static GameLength ParseLength(string length) => length switch
    {
        Short => GameLength.Short,
        Medium => GameLength.Medium,
        Long => GameLength.Long,
        Unknown => GameLength.Unknown,
        _ => throw new ArgumentOutOfRangeException(nameof(length), length, null),
    };

    public static string Of(GameLength length) => length switch
    {
        GameLength.Short => Short,
        GameLength.Medium => Medium,
        GameLength.Long => Long,
        GameLength.Unknown => Unknown,
        _ => throw new ArgumentOutOfRangeException(nameof(length), length, null),
    };

    public static string Of(TasteFeatureKind kind) => kind switch
    {
        TasteFeatureKind.StoreTag => StoreTag,
        TasteFeatureKind.Genre => Genre,
        TasteFeatureKind.Theme => Theme,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}

/// <param name="Games">The games that may be finished, the last played first, each as in the library.</param>
public sealed record MaybeFinishedResponse(IReadOnlyList<LibraryGameResponse> Games);

/// <param name="Status">to_play, playing, paused, finished or dropped.</param>
/// <param name="Since">The date to set it with, to put back a status an earlier read gave; now when absent.
/// Not before 1970.</param>
public sealed class StatusRequest : IValidatableObject
{
    [Required, AllowedValues(StatusWords.ToPlay, StatusWords.Playing, StatusWords.Paused, StatusWords.Finished, StatusWords.Dropped)]
    public string Status { get; init; } = "";

    public DateTimeOffset? Since { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        PutBackDates.Check(Since, nameof(Since));
}

/// <summary>A favourite to put back as an earlier read gave it.</summary>
/// <param name="Since">When it was said: not before 1970.</param>
public sealed class FavouriteRequest : IValidatableObject
{
    public required DateTimeOffset Since { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        PutBackDates.Check(Since, nameof(Since));
}

/// <summary>An earlier answer that a game is not finished, to put back as an earlier read gave it.</summary>
/// <param name="PlaytimeSeconds">The time the game had been played when it was given: at most a century.</param>
/// <param name="At">When it was given, not before 1970.</param>
public sealed class NotFinishedRequest : IValidatableObject
{
    /// <summary>A century of play, in seconds: more than anyone plays, and far less than a time can hold.</summary>
    private const long MostSeconds = 100L * 365 * 24 * 3600;

    [Range(1, MostSeconds)]
    public required long PlaytimeSeconds { get; init; }

    public required DateTimeOffset At { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        PutBackDates.Check(At, nameof(At));
}

/// <summary>The dates a body puts back, which an earlier read gave: none comes before 1970.</summary>
internal static class PutBackDates
{
    public static IEnumerable<ValidationResult> Check(DateTimeOffset? date, string member)
    {
        if (date < DateTimeOffset.UnixEpoch)
        {
            yield return new ValidationResult("The date is before 1970.", [member]);
        }
    }
}

/// <summary>The sources the instance credits.</summary>
/// <param name="Credits">One per source; empty when none is to be credited.</param>
public sealed record CreditsResponse(IReadOnlyList<CreditResponse> Credits)
{
    public static CreditsResponse From(IReadOnlyList<Credit> credits) =>
        new([.. credits.Select(credit => new CreditResponse(credit.Source, credit.Label, credit.Url.ToString()))]);
}

/// <param name="Source">The source, as the API names it: igdb.</param>
/// <param name="Label">Its name, as people know it.</param>
/// <param name="Url">Its home page, which the credit leads to.</param>
public sealed record CreditResponse(string Source, string Label, string Url);

/// <summary>The games the signed-in account took out of its library.</summary>
/// <param name="Games">One item per game, by name.</param>
public sealed record RemovedGamesResponse(IReadOnlyList<RemovedGameResponse> Games);

/// <param name="GameId">The game, whatever the store.</param>
/// <param name="Name">The game's name; null while no source has named it.</param>
/// <param name="BackSince">The notice to show: the date of the earliest answer of a store that listed
/// the game again, among the entries whose notice was not dismissed. Null when no store lists it again,
/// or the notice was dismissed.</param>
/// <param name="Entries">The entries taken out, at least one.</param>
public sealed record RemovedGameResponse(Guid GameId, string? Name, DateTimeOffset? BackSince, IReadOnlyList<RemovedEntryResponse> Entries)
{
    public static RemovedGameResponse From(RemovedGame game) =>
        new(
            game.GameId,
            game.Name,
            game.BackSince,
            [
                .. game.Entries.Select(entry => new RemovedEntryResponse(
                    entry.StoreEntryId,
                    entry.LinkedAccountId,
                    entry.Source,
                    entry.ExternalId,
                    entry.RemovedAt,
                    entry.ListedAgainSince,
                    entry.NoticeDismissedAt)),
            ]);
}

/// <param name="StoreEntryId">The game as its store knows it.</param>
/// <param name="LinkedAccountId">The store account it was owned through.</param>
/// <param name="Source">The store.</param>
/// <param name="ExternalId">The game's id in that store.</param>
/// <param name="RemovedAt">When it was taken out of the library.</param>
/// <param name="ListedAgainSince">The date of the earliest answer of the store that listed it again,
/// while none has left it out since; null while the store does not list it.</param>
/// <param name="NoticeDismissedAt">When the notice that it is back was dismissed, for good; null otherwise.</param>
public sealed record RemovedEntryResponse(
    Guid StoreEntryId,
    Guid LinkedAccountId,
    string Source,
    string ExternalId,
    DateTimeOffset RemovedAt,
    DateTimeOffset? ListedAgainSince,
    DateTimeOffset? NoticeDismissedAt);

/// <param name="StoreEntryId">The game as that store knows it. A library entry names it as its store_entry_id.</param>
/// <param name="Source">The store.</param>
/// <param name="ExternalId">The game's id in that store (Steam: the app id).</param>
/// <param name="SteamOs">Whether the game runs on SteamOS, as the store says after trying it; null when it did
/// not, or while it was not asked.</param>
public sealed record GameStoreResponse(
    Guid StoreEntryId,
    string Source,
    string ExternalId,
    [property: AllowedValues(SteamOsWords.Compatible, SteamOsWords.Unsupported, null)] string? SteamOs)
{
    public static GameStoreResponse From(GameStore store) =>
        new(store.StoreEntryId, store.Source, store.ExternalId, store.SteamOs is { } support ? SteamOsWords.Of(support) : null);
}

/// <param name="Position">One for the most played game of the library; two games played as long share theirs.</param>
/// <param name="Launched">How many games of the library were launched, this one included: the same
/// figure as launched in the library's figures.</param>
public sealed record GameRankResponse(int Position, int Launched);

/// <summary>What was played of one game, month by month.</summary>
/// <param name="Months">The months the game was played in, the earliest first. A month with nothing
/// played is left out: the years of the library say which days are counted at all.</param>
public sealed record GameMonthsResponse(IReadOnlyList<GameMonthResponse> Months)
{
    public static GameMonthsResponse From(IReadOnlyList<GameMonth> months) =>
        new([.. months.Select(month => new GameMonthResponse(month.Month, (long)month.Playtime.TotalSeconds, YearWords.Of(month.Source)))]);
}

/// <param name="Month">The first day of the month.</param>
/// <param name="Seconds">What was played of the game that month, added up over its entries; more than zero.</param>
/// <param name="Source">review: the store's review of that year, exact to the month. readings: the growth
/// of the game's totals between the daily readings of that month, in the account's time zone.</param>
public sealed record GameMonthResponse(DateOnly Month, long Seconds, [property: AllowedValues(YearWords.Review, YearWords.Readings)] string Source);

/// <summary>What was played in one month, game by game.</summary>
/// <param name="Month">The first day of the month.</param>
/// <param name="Source">review or readings, as the month's year is counted; null when nothing counts that
/// month: its year has no review, and the readings had not started, or the month is still to come.</param>
/// <param name="FirstDay">The first day counted; null with no source.</param>
/// <param name="LastDay">The last day counted; null with no source.</param>
/// <param name="Games">The games played that month, the most played first; empty when nothing was.</param>
public sealed record LibraryMonthResponse(
    DateOnly Month,
    [property: AllowedValues(YearWords.Review, YearWords.Readings)] string? Source,
    DateOnly? FirstDay,
    DateOnly? LastDay,
    IReadOnlyList<MonthGameResponse> Games)
{
    public static LibraryMonthResponse From(LibraryMonth month) =>
        new(
            month.Month,
            month.Source is { } source ? YearWords.Of(source) : null,
            month.From,
            month.To,
            [.. month.Games.Select(game => new MonthGameResponse(game.GameId, game.Name, (long)game.Playtime.TotalSeconds))]);
}

/// <param name="GameId">The game. A review counts every game played: it may not be in the library.</param>
/// <param name="Name">The game's name; null while no source has named it.</param>
/// <param name="Seconds">What was played of it that month; more than zero.</param>
public sealed record MonthGameResponse(Guid GameId, string? Name, long Seconds);

/// <summary>Where a time was counted from, as the API spells it.</summary>
internal static class YearWords
{
    public const string Review = "review";
    public const string Readings = "readings";

    public static string Of(YearSource source) => source switch
    {
        YearSource.Review => Review,
        YearSource.Readings => Readings,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };
}

/// <param name="Id">The sync.</param>
/// <param name="LinkedAccountId">The store account that was read.</param>
/// <param name="Trigger">Why it ran: scheduled (the reading of the day) or manual (it was asked for).</param>
/// <param name="StartedAt">When it started.</param>
/// <param name="FinishedAt">When it ended.</param>
/// <param name="Outcome">succeeded: the store answered a library, and it was recorded. nothing_visible:
/// the store answered and showed no game, as it does for a profile whose game details are private; the
/// library is left as it was. failed: the store could not be read.</param>
/// <param name="Error">Why it failed, null unless it did: not_configured (the instance has no access to
/// the store), refused (the store refused that access), unavailable (the store did not answer; trying
/// again may work) or unreadable (the store answered something that cannot be read).</param>
/// <param name="OwnKey">True when it read, or was to read, with the key its owner gave on the account
/// rather than the instance's: a refused, or a not_configured (the instance can no longer read the key it
/// kept), is then that key's. A key given is the only one tried.</param>
public sealed record SyncRunResponse(
    Guid Id,
    Guid LinkedAccountId,
    [property: AllowedValues(SyncWords.Scheduled, SyncWords.Manual)] string Trigger,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    [property: AllowedValues(SyncWords.Succeeded, SyncWords.NothingVisible, SyncWords.Failed)] string Outcome,
    [property: AllowedValues(SyncWords.NotConfigured, SyncWords.Refused, SyncWords.Unavailable, SyncWords.Unreadable)] string? Error,
    bool OwnKey)
{
    public static SyncRunResponse From(SyncRun run) =>
        new(
            run.Id,
            run.LinkedAccountId,
            SyncWords.Of(run.Trigger),
            run.StartedAt,
            run.FinishedAt,
            SyncWords.Of(run.Outcome),
            run.Error is { } error ? SyncWords.Of(error) : null,
            run.OwnCredential);
}

/// <summary>A sync, as the API spells it.</summary>
internal static class SyncWords
{
    public const string Scheduled = "scheduled";
    public const string Manual = "manual";
    public const string Succeeded = "succeeded";
    public const string NothingVisible = "nothing_visible";
    public const string Failed = "failed";
    public const string NotConfigured = "not_configured";
    public const string Refused = "refused";
    public const string Unavailable = "unavailable";
    public const string Unreadable = "unreadable";

    public static string Of(SyncTrigger trigger) => trigger switch
    {
        SyncTrigger.Scheduled => Scheduled,
        SyncTrigger.Manual => Manual,
        _ => throw new ArgumentOutOfRangeException(nameof(trigger), trigger, null),
    };

    public static string Of(SyncOutcome outcome) => outcome switch
    {
        SyncOutcome.Succeeded => Succeeded,
        SyncOutcome.NothingVisible => NothingVisible,
        SyncOutcome.Failed => Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };

    public static string Of(SourceError error) => error switch
    {
        SourceError.NotConfigured => NotConfigured,
        SourceError.Refused => Refused,
        SourceError.Unavailable => Unavailable,
        SourceError.Unreadable => Unreadable,
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };
}

internal static class Seconds
{
    public static long? Of(TimeSpan? time) => time is { } said ? (long)said.TotalSeconds : null;
}

/// <param name="Members">The members, in the order of their display names.</param>
public sealed record MembersResponse(IReadOnlyList<MemberResponse> Members);

/// <summary>An account that shares something with the signed-in account, known by its id and its display
/// name, never by its e-mail.</summary>
/// <param name="Library">It shares its games and the time played on each.</param>
/// <param name="Opinions">It shares the statuses it set by hand, its favourites and the games with no end.</param>
/// <param name="Activity">It shares when it played: the last session, the recent time, the status from play.</param>
public sealed record MemberResponse(Guid AccountId, string DisplayName, bool Library, bool Opinions, bool Activity)
{
    public static MemberResponse From(Member member) =>
        new(member.AccountId, member.DisplayName, member.Library, member.Opinions, member.Activity);
}

/// <param name="Member">Whose library it is, and what they share.</param>
/// <param name="Total">How many games the library holds in all.</param>
public sealed record MemberLibraryResponse(MemberResponse Member, int Total, int Offset, int Limit, IReadOnlyList<MemberGameResponse> Games);

/// <summary>A game of a member's library, as the signed-in account may see it: what a part the member does
/// not share holds is null.</summary>
/// <param name="GameId">The game, whatever the store: its cover is that of the cover route.</param>
/// <param name="Name">The game's name; null while no source has named it.</param>
/// <param name="Stores">The stores the member owns it through (steam), each once.</param>
/// <param name="PlaytimeSeconds">The total played; null when no store ever said.</param>
/// <param name="RecentPlaytimeSeconds">What was played lately, as in the library; null without the activity.</param>
/// <param name="LastPlayedAt">The last session; null without the activity, or when no store says.</param>
/// <param name="Genres">The game's genres, as IGDB names them (English).</param>
/// <param name="Themes">The game's themes, likewise.</param>
/// <param name="NormallySeconds">How long players say it takes at a normal pace; null while IGDB says none.</param>
/// <param name="StoreTags">The tags its stores' players gave it, as keys, the heaviest first.</param>
/// <param name="Status">Set by hand, with the opinions; from play, with the activity and while none is set
/// by hand that the member shares. Null otherwise.</param>
/// <param name="EndlessSince">When the member said the game has no end; null without the opinions.</param>
/// <param name="FavouriteSince">When the member made it a favourite; null without the opinions.</param>
public sealed record MemberGameResponse(
    Guid GameId,
    string? Name,
    IReadOnlyList<string> Stores,
    long? PlaytimeSeconds,
    long? RecentPlaytimeSeconds,
    DateTimeOffset? LastPlayedAt,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Themes,
    int? NormallySeconds,
    IReadOnlyList<string> StoreTags,
    GameStatusResponse? Status,
    DateTimeOffset? EndlessSince,
    DateTimeOffset? FavouriteSince)
{
    public static MemberGameResponse From(OwnedGame game) =>
        new(
            game.GameId,
            game.Name,
            [.. game.Entries.Select(entry => entry.Source).Distinct()],
            Seconds.Of(game.Playtime),
            Seconds.Of(game.RecentPlaytime),
            game.LastPlayedAt,
            game.Genres ?? [],
            game.Themes ?? [],
            game.NormallySeconds,
            game.StoreTags ?? [],
            GameStatusResponse.From(game.Standing?.Status),
            game.Standing?.EndlessSince,
            game.Standing?.FavouriteSince);
}

/// <summary>What the account wishes for.</summary>
/// <param name="Total">How many games the account wishes for, whatever part of them this answer holds.</param>
/// <param name="Offset">How many games come before the first of this answer, in the wishlist's order.</param>
/// <param name="Limit">The most games this answer could hold.</param>
/// <param name="Games">The games wished.</param>
/// <param name="ReadAt">When a wishlist of the account was last read; null while none was.</param>
/// <param name="Country">The country the prices are in, as the account's store country says.</param>
/// <param name="Wish">What was understood of q, and the words that were not; null without q.</param>
/// <param name="Wished">How many games are wished in all, whatever q.</param>
public sealed record WishlistResponse(
    int Total, int Offset, int Limit, IReadOnlyList<WishedGameResponse> Games, DateTimeOffset? ReadAt, string Country, WishResponse? Wish, int Wished)
{
    public static WishlistResponse From(WishlistPage page, int offset, int limit) =>
        new(
            page.Total,
            offset,
            limit,
            [.. page.Games.Select(game => WishedGameResponse.From(game, page))],
            page.ReadAt,
            page.Country.Country,
            page.Wish is { } wish ? WishResponse.From(wish) : null,
            page.Wished);
}

/// <param name="Id">The game.</param>
/// <param name="Name">Its name; null while the store has given none.</param>
/// <param name="Priority">Its rank as the account ordered its wishlist, the best of its wishlists; 0 when
/// it was never ranked.</param>
/// <param name="AddedAt">When it was first wished, when the store says.</param>
/// <param name="Price">What it costs in the account's country; null until it was read there.</param>
/// <param name="Score">How close it is to the account's taste, about 0 to 1, as the next games' score: only the
/// order means something. Null when the taste shares nothing with it.</param>
/// <param name="Reason">What it shares with the taste, or what answered q, and the games played closest to it.</param>
/// <param name="NormallySeconds">How long it takes at a normal pace, as IGDB says; null when it does not.</param>
/// <param name="Unplayed">The games of the library never launched that are close to it, the closest first: three
/// at most, none when no such game is close enough.</param>
/// <param name="SteamOs">Whether it runs on SteamOS, as its store says after trying it; null when it did not, or
/// while it was not asked.</param>
public sealed record WishedGameResponse(
    Guid Id,
    string? Name,
    int Priority,
    DateTimeOffset? AddedAt,
    GamePriceResponse? Price,
    double? Score,
    NextGameReasonResponse Reason,
    int? NormallySeconds,
    IReadOnlyList<UnplayedGameResponse> Unplayed,
    [property: AllowedValues(SteamOsWords.Compatible, SteamOsWords.Unsupported, null)] string? SteamOs)
{
    public static WishedGameResponse From(WishedGame game, WishlistPage page)
    {
        var price = page.Prices.GetValueOrDefault(game.GameId);
        var fit = page.Fits[game.GameId];
        return new(
            game.GameId,
            game.Name,
            game.Priority,
            game.AddedAt,
            price is null ? null : GamePriceResponse.From(price),
            fit.Taste is { } taste ? Math.Round(taste, 4) : null,
            new NextGameReasonResponse([.. fit.Features.Select(ReasonFeatureResponse.From)], [.. fit.Like.Select(LikeGameResponse.From)]),
            page.Lengths.TryGetValue(game.GameId, out var seconds) ? seconds : null,
            [.. page.Unplayed[game.GameId].Select(UnplayedGameResponse.From)],
            page.SteamOs.TryGetValue(game.GameId, out var support) ? SteamOsWords.Of(support) : null);
    }
}

/// <param name="GameId">A game of the library never launched.</param>
/// <param name="Name">Its name; null while no source has named it.</param>
/// <param name="CoverSource">As in the library: the cover the account chose, null for the game's own.</param>
/// <param name="NormallySeconds">How long it takes at a normal pace, as IGDB says; null when it does not.</param>
public sealed record UnplayedGameResponse(Guid GameId, string? Name, string? CoverSource, int? NormallySeconds)
{
    public static UnplayedGameResponse From(UnplayedGame game) => new(game.GameId, game.Name, game.CoverSource, game.NormallySeconds);
}

/// <param name="Country">The account's store country, the prices' country.</param>
/// <param name="Periods">Each price the game had there, the earliest first.</param>
public sealed record PriceHistoryResponse(string Country, IReadOnlyList<PricePeriodResponse> Periods)
{
    public static PriceHistoryResponse From(PriceHistory history) =>
        new(history.Country.Country, [.. history.Periods.Select(PricePeriodResponse.From)]);
}

/// <param name="Currency">ISO 4217 (EUR, USD).</param>
/// <param name="FinalCents">What it cost, in cents.</param>
/// <param name="OriginalCents">What it cost without a discount.</param>
/// <param name="DiscountPercent">Its discount, 0 without one.</param>
/// <param name="StartedAt">The reading that found it first.</param>
/// <param name="LastSeenAt">The last reading that found it.</param>
/// <param name="EndedAt">The reading that found it changed, or the game free or no longer sold; null while it holds.</param>
public sealed record PricePeriodResponse(
    string Currency, long FinalCents, long OriginalCents, int DiscountPercent, DateTimeOffset StartedAt, DateTimeOffset LastSeenAt, DateTimeOffset? EndedAt)
{
    public static PricePeriodResponse From(PricePeriod period) =>
        new(period.Currency, period.Final, period.Original, period.DiscountPercent, period.StartedAt, period.LastSeenAt, period.EndedAt);
}

/// <summary>A game's price in a country, as it was last read, every amount in the currency's smallest unit
/// (cents).</summary>
/// <param name="Currency">ISO 4217 (EUR, USD); null, with every amount, when the game is free or not sold
/// there.</param>
/// <param name="FinalCents">What it costs today.</param>
/// <param name="OriginalCents">What it costs without a discount.</param>
/// <param name="DiscountPercent">Today's discount, 0 without one.</param>
/// <param name="DiscountEndsAt">When today's discount ends, when the store says.</param>
/// <param name="LowestRecentCents">The lowest of the store's own last 30 days, when it says.</param>
/// <param name="LowestSeenCents">The lowest it cost since it was first read in this country, in this currency.</param>
/// <param name="LowestSeenAt">The last reading that found it at that price.</param>
/// <param name="Since">When it began costing what it costs today.</param>
/// <param name="Free">Whether it is free to play.</param>
/// <param name="ReadAt">When it was last read.</param>
/// <param name="ReviewPercent">The share of its players' reviews that are positive, when the store says.</param>
/// <param name="ReviewCount">How many reviews that share is of.</param>
public sealed record GamePriceResponse(
    string? Currency,
    long? FinalCents,
    long? OriginalCents,
    int? DiscountPercent,
    DateTimeOffset? DiscountEndsAt,
    long? LowestRecentCents,
    long? LowestSeenCents,
    DateTimeOffset? LowestSeenAt,
    DateTimeOffset? Since,
    bool Free,
    DateTimeOffset ReadAt,
    int? ReviewPercent,
    int? ReviewCount)
{
    public static GamePriceResponse From(GamePrice price) =>
        new(
            price.Price?.Currency,
            price.Price?.Final,
            price.Price?.Original,
            price.Price?.DiscountPercent,
            price.Price?.DiscountEndsAt,
            price.Price?.LowestRecent,
            price.LowestSeen,
            price.LowestSeenAt,
            price.Since,
            price.Free,
            price.ReadAt,
            price.ReviewPercent,
            price.ReviewCount);
}

/// <param name="Country">The country the account's prices are read in, ISO 3166 two letters (FR).</param>
/// <param name="Chosen">Whether the account chose it; the instance's otherwise.</param>
public sealed record StoreCountryResponse(string Country, bool Chosen)
{
    public static StoreCountryResponse From(OwnerCountry country) => new(country.Country, country.Chosen);
}

/// <param name="Country">A country, ISO 3166 two letters (FR), whatever their case.</param>
public sealed class StoreCountryRequest
{
    [Required, StringLength(2, MinimumLength = 2)]
    public string Country { get; init; } = "";
}
