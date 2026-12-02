namespace Respawn.Games;

/// <summary>Where a game stands for one account: to play, playing, paused, finished or dropped.</summary>
public enum GameStatus
{
    /// <summary>Meant to be played: set by hand.</summary>
    ToPlay,

    /// <summary>Being played: by hand, or from its sessions while the last is younger than
    /// <see cref="StatusFromPlay.PausedAfter"/>.</summary>
    Playing,

    /// <summary>Played, then left for a while: by hand, or from its sessions once the last is older.</summary>
    Paused,

    /// <summary>Played to its end: set by hand.</summary>
    Finished,

    /// <summary>Left for good: set by hand.</summary>
    Dropped,
}

/// <summary>Who set a status.</summary>
public enum StatusOrigin
{
    /// <summary>The account, by hand. A status set by hand stays until the account takes it away: what is
    /// played never changes it.</summary>
    Hand,

    /// <summary>The account's sessions, as the readings show them (playing, paused).</summary>
    Play,
}

/// <summary>A game's status for one account, who set it and since when.</summary>
/// <param name="Since">By hand, when it was chosen. From play, when the sessions made it so: the last
/// session for playing, <see cref="StatusFromPlay.PausedAfter"/> after it for paused.</param>
public sealed record StatusSet(GameStatus Status, StatusOrigin Origin, DateTimeOffset Since);

/// <summary>What one account says of a game, apart from what it played of it: its status, whether it
/// has no end to reach, and whether it is a favourite. A per-account record of the catalogue's game, whatever the store, whether the
/// game is in the library or not.</summary>
/// <param name="Status">Null while it has none: never set by hand, and no session to follow (a game never
/// launched, or one outside the library).</param>
/// <param name="EndlessSince">When the account said the game has no end to reach (a sandbox, a game
/// played on and on), which takes it out of what may be finished; null while it did not.</param>
/// <param name="NotFinished">The account's last answer that the game, offered as maybe finished, is not;
/// null while it gave none, or took it back.</param>
/// <param name="FavouriteSince">When the account said the game is a favourite (a "coup de cœur"), whatever
/// its status; null while it did not.</param>
public sealed record GameStanding(
    StatusSet? Status, DateTimeOffset? EndlessSince, NotFinishedAnswer? NotFinished = null, DateTimeOffset? FavouriteSince = null)
{
    public static readonly GameStanding None = new(null, null);
}

/// <summary>An answer that a game offered as maybe finished is not, with the time played when it was given:
/// the game is not offered again until it is played a good deal more (<see cref="MaybeFinished.Again"/>).</summary>
public sealed record NotFinishedAnswer(TimeSpan Playtime, DateTimeOffset At);

/// <summary>The games that may be finished: played as long as players say it takes, and not yet said to be
/// finished, given up, endless or not finished. Worked out at each read, like
/// <see cref="StatusFromPlay"/>: time only offers a game, its owner says whether it is finished.</summary>
public static class MaybeFinished
{
    /// <summary>How much longer a game answered "not finished" must be played, against the time it had then,
    /// before it is offered again: half as long again. Measured on a library's four years of monthly
    /// playtime, half brought back 7 of the 56 games offered, a quarter 8 (and some of them twice), twice
    /// as long 1; a game finished in between can be said so from its page.</summary>
    public const double Again = 1.5;

    /// <summary>Whether a game of the library is offered: its playtime reaches the game database's normal
    /// duration; it is not finished or dropped by hand, nor said to have no end; and, answered "not
    /// finished", it was played half as long again since. An answer given over more time than the game has
    /// now (an account unlinked since, a store entry taken out) no longer holds: the game is offered again
    /// rather than kept back by time it lost.</summary>
    public static bool Offers(OwnedGame game)
    {
        if (game.NormallySeconds is not > 0 || game.Playtime is not { } played
            || played < TimeSpan.FromSeconds(game.NormallySeconds.Value))
        {
            return false;
        }

        var said = game.Standing ?? GameStanding.None;
        return said.EndlessSince is null
            && said.Status is not { Origin: StatusOrigin.Hand, Status: GameStatus.Finished or GameStatus.Dropped }
            && (said.NotFinished is not { } answer || played < answer.Playtime || played >= answer.Playtime * Again);
    }
}

/// <summary>The status a game's sessions give it while its owner set none, worked out each time it is
/// read rather than kept: taking a status set by hand away gives the game straight back to its sessions,
/// and a change of the delay changes every game at once. Finished and dropped are never guessed.</summary>
public static class StatusFromPlay
{
    /// <summary>How long after its last session a game played stops being "playing" and is "paused".</summary>
    public static readonly TimeSpan PausedAfter = TimeSpan.FromDays(30);

    /// <summary>What the owner said, with the status its sessions give it when they set none: playing
    /// while the last session is younger than <see cref="PausedAfter"/>, paused after. A game never
    /// launched, or whose store never said when it was last played, has none.</summary>
    public static GameStanding Follow(GameStanding said, DateTimeOffset? lastPlayedAt, DateTimeOffset now) =>
        said.Status is not null || lastPlayedAt is not { } last
            ? said
            : said with
            {
                Status = now - last < PausedAfter
                    ? new StatusSet(GameStatus.Playing, StatusOrigin.Play, last)
                    : new StatusSet(GameStatus.Paused, StatusOrigin.Play, last + PausedAfter),
            };
}

/// <summary>The words of a status, in one place: the API speaks them, the database stores them (a row
/// reads as what the account chose) and its checks list them.</summary>
public static class StatusWords
{
    public const string ToPlay = "to_play";
    public const string Playing = "playing";
    public const string Paused = "paused";
    public const string Finished = "finished";
    public const string Dropped = "dropped";

    public const string Hand = "hand";
    public const string Play = "play";

    /// <summary>The longest word, for the column that keeps one.</summary>
    public const int MaxLength = 16;

    public static IReadOnlyList<string> Statuses { get; } = [ToPlay, Playing, Paused, Finished, Dropped];

    public static string Of(GameStatus status) => status switch
    {
        GameStatus.ToPlay => ToPlay,
        GameStatus.Playing => Playing,
        GameStatus.Paused => Paused,
        GameStatus.Finished => Finished,
        GameStatus.Dropped => Dropped,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static string Of(StatusOrigin origin) => origin switch
    {
        StatusOrigin.Hand => Hand,
        StatusOrigin.Play => Play,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, null),
    };

    public static GameStatus ToStatus(string word) => word switch
    {
        ToPlay => GameStatus.ToPlay,
        Playing => GameStatus.Playing,
        Paused => GameStatus.Paused,
        Finished => GameStatus.Finished,
        Dropped => GameStatus.Dropped,
        _ => throw new ArgumentOutOfRangeException(nameof(word), word, "not a status"),
    };
}
