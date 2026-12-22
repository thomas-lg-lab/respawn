namespace Respawn.Games.Ports;

/// <summary>What the other members of the instance share with an account, as Accounts says who shares
/// what (the contract Accounts made for the other modules). It writes nothing.</summary>
public interface IMemberService
{
    /// <summary>The accounts that share at least one scope with <paramref name="viewerId"/>, in the order
    /// of their display names, each with every scope it shares with them.</summary>
    Task<IReadOnlyList<Member>> GetMembersAsync(Guid viewerId, CancellationToken ct);

    /// <summary>A page of the library of <paramref name="memberId"/>, as <paramref name="viewerId"/> may
    /// see it (<see cref="SharedView"/>). Throws <see cref="GamesError.UnknownMember"/> when that account
    /// does not share its library with the viewer, whether it exists or not, so the answer says nothing of
    /// who has an account. Only by name or by time played: the last session is the activity's.</summary>
    Task<MemberLibraryPage> GetLibraryAsync(Guid viewerId, Guid memberId, LibrarySort sort, int offset, int limit, CancellationToken ct);
}
