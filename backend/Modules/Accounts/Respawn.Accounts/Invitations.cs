namespace Respawn.Accounts;

/// <summary>An invitation an administrator made and nobody used yet: it lets one person create an account
/// while registration is closed, once, until it expires. Its token is never kept, only its digest.</summary>
public sealed record Invitation(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

/// <summary>An invitation just made, with its token: the one time it is told, to the administrator.</summary>
public sealed record NewInvitation(Invitation Invitation, string Token);

/// <summary>What an invitation's token is worth at a moment.</summary>
public enum InvitationState
{
    Valid,
    Unknown,
    Used,
    Expired,
}

/// <summary>What checking a token said: its state, and when it expires (null for an unknown token).</summary>
public sealed record InvitationCheck(InvitationState State, DateTimeOffset? ExpiresAt);
