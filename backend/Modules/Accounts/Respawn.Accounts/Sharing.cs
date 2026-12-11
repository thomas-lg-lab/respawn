namespace Respawn.Accounts;

/// <summary>What an account may share with a group, each part apart, each private until its owner shares
/// it. Library: the games owned and their total time. Opinions: the statuses set by hand, the favourites,
/// the games said to have no end. Activity: when the games were played, and the statuses followed from
/// play. What the other modules show of each is theirs to say; Accounts only keeps who shares what.</summary>
public enum ShareScope
{
    Library,
    Opinions,
    Activity,
}

/// <summary>The words of the scopes, in the API and in the database.</summary>
public static class ShareWords
{
    public const string Library = "library";
    public const string Opinions = "opinions";
    public const string Activity = "activity";

    public static string Of(ShareScope scope) => scope switch
    {
        ShareScope.Library => Library,
        ShareScope.Opinions => Opinions,
        ShareScope.Activity => Activity,
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, null),
    };

    public static ShareScope? Parse(string? word) => word switch
    {
        Library => ShareScope.Library,
        Opinions => ShareScope.Opinions,
        Activity => ShareScope.Activity,
        _ => null,
    };
}

/// <summary>One scope as its owner sees it: shared since a moment, or private (<c>Since</c> null).</summary>
public sealed record ShareState(ShareScope Scope, DateTimeOffset? Since);

/// <summary>Another member of a group, by display name only: never an e-mail.</summary>
public sealed record GroupMember(string DisplayName, DateTimeOffset JoinedAt);

/// <summary>The group an account shares with, as that account sees it: its other members, and when the
/// account itself joined (null while it is in no group yet).</summary>
public sealed record SharingGroup(string Name, bool IsDefault, DateTimeOffset? JoinedAt, IReadOnlyList<GroupMember> OthersByJoining);

/// <summary>What an account shares and with whom. <c>AskFor</c>: the member who joined since the account
/// last answered the question "share your library?", or since it joined, while it shares no library;
/// the latest of them, null when there is nothing to ask.</summary>
public sealed record Sharing(IReadOnlyList<ShareState> Scopes, SharingGroup Group, GroupMember? AskFor)
{
    /// <summary>The rule of the question, worked out from what is kept: nothing about it is stored but
    /// when the account last answered it.</summary>
    public static Sharing Of(IReadOnlyDictionary<ShareScope, DateTimeOffset> shared, SharingGroup group, DateTimeOffset? answeredAt)
    {
        var scopes = Enum.GetValues<ShareScope>()
            .Select(scope => new ShareState(scope, shared.TryGetValue(scope, out var since) ? since : null))
            .ToList();

        GroupMember? askFor = null;
        if (!shared.ContainsKey(ShareScope.Library) && group.JoinedAt is { } joined)
        {
            // Those who were there when the account came, or when it last said "not now", were already
            // asked about: only a newcomer asks again. A member who joined in the same instant is not one.
            var since = answeredAt is { } answered && answered > joined ? answered : joined;
            askFor = group.OthersByJoining.LastOrDefault(member => member.JoinedAt > since);
        }

        return new Sharing(scopes, group, askFor);
    }
}
