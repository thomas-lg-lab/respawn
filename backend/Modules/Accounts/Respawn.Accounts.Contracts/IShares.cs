namespace Respawn.Accounts.Contracts;

/// <summary>What an account may share with the members of a group it belongs to. The same three parts as
/// the account screen's; what each shows is the asking module's to say.</summary>
public enum SharedScope
{
    /// <summary>The games owned and their total time.</summary>
    Library,

    /// <summary>The statuses set by hand, the favourites, the games said to have no end.</summary>
    Opinions,

    /// <summary>When the games were played, and the statuses followed from play.</summary>
    Activity,
}

/// <summary>An account that shares something with the one asking, known by its id and its display name,
/// never by its e-mail.</summary>
public sealed record Sharer(Guid AccountId, string DisplayName);

/// <summary>Who shares what with whom, as another module may ask it. Implemented by Accounts.</summary>
public interface IShares
{
    /// <summary>The accounts that share <paramref name="scope"/> with <paramref name="viewerId"/>: they
    /// share it with a group both belong to. The viewer is never among them; each account is there once,
    /// in the order of their display names.</summary>
    Task<IReadOnlyList<Sharer>> WhoSharesAsync(Guid viewerId, SharedScope scope, CancellationToken ct);
}
