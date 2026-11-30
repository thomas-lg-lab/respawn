namespace Respawn.Games;

/// <summary>Where a game stands for one account: to play, playing, paused, finished or dropped.</summary>
public enum GameStatus
{
    /// <summary>Meant to be played: set by hand.</summary>
    ToPlay,

    /// <summary>Being played.</summary>
    Playing,

    /// <summary>Played, then left for a while.</summary>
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
public sealed record StatusSet(GameStatus Status, StatusOrigin Origin, DateTimeOffset Since);

/// <summary>What one account says of a game, apart from what it played of it: its status, and whether it
/// has no end to reach. A per-account record of the catalogue's game, whatever the store, whether the
/// game is in the library or not.</summary>
/// <param name="Status">Null while it has none: never set by hand, and nothing set from the sessions.</param>
/// <param name="EndlessSince">When the account said the game has no end to reach (a sandbox, a game
/// played on and on), which takes it out of what may be finished; null while it did not.</param>
public sealed record GameStanding(StatusSet? Status, DateTimeOffset? EndlessSince)
{
    public static readonly GameStanding None = new(null, null);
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
