namespace Respawn.Games;

/// <summary>An account that shares something with the one asking, and what: never the asking account itself.
/// The three scopes are those of the account screen (<see cref="Accounts.Contracts.SharedScope"/>), said
/// here so that only the core knows the contract.</summary>
public sealed record Member(Guid AccountId, string DisplayName, bool Library, bool Opinions, bool Activity);

/// <summary>A page of a member's library as the one asking may see it: every game holds only what the
/// member's scopes show.</summary>
public sealed record MemberLibraryPage(Member Member, int Total, IReadOnlyList<OwnedGame> Games);

/// <summary>What each scope shows of a game, applied to a game as its owner sees it: what a scope not shared
/// holds is taken away, so nothing past this point can show it by mistake.</summary>
public static class SharedView
{
    /// <summary>The game, keeping its name, its stores and what the game database and the stores' players
    /// say of it (the same for everyone); the time played with the library; the status set by hand, the
    /// favourite and the endless mark with the opinions; the last session, the recent time and the status
    /// from play with the activity. The answer to "not finished" and the cover chosen are never shown.</summary>
    public static OwnedGame Of(OwnedGame game, Member member, DateTimeOffset now) =>
        game with
        {
            Playtime = member.Library ? game.Playtime : null,
            RecentPlaytime = member.Activity ? game.RecentPlaytime : null,
            LastPlayedAt = member.Activity ? game.LastPlayedAt : null,
            Entries = [.. game.Entries.Select(entry => entry with
            {
                Playtime = member.Library ? entry.Playtime : null,
                RecentPlaytime = member.Activity ? entry.RecentPlaytime : null,
                LastPlayedAt = member.Activity ? entry.LastPlayedAt : null,
                CoverSource = null,
                Standing = null,
            })],
            CoverSource = null,
            Standing = Standing(game, member, now),
        };

    private static GameStanding Standing(OwnedGame game, Member member, DateTimeOffset now)
    {
        var said = game.Standing ?? GameStanding.None;
        var byHand = said.Status is { Origin: StatusOrigin.Hand } status ? status : null;
        var shown = new GameStanding(
            member.Opinions ? byHand : null,
            member.Opinions ? said.EndlessSince : null,
            null,
            member.Opinions ? said.FavouriteSince : null);

        // A status by hand hides the one play gives: worked out again from the sessions alone when only
        // the activity is shared, so the status by hand does not show through it.
        return member.Activity ? StatusFromPlay.Follow(shown, game.LastPlayedAt, now) : shown;
    }
}
