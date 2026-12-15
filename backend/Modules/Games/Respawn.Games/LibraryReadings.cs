namespace Respawn.Games;

/// <summary>What one game of a reading leaves of it.</summary>
/// <param name="Said">What the reading said of the game, for the history: always kept.</param>
/// <param name="Owned">What is known of the game once the reading is taken; null when the reading changes
/// nothing of it.</param>
/// <param name="Rename">The name its store entry now takes; null when it keeps its own.</param>
public sealed record ReadItem(Observation Said, Ownership? Owned, StoreEntryRename? Rename);

/// <summary>How a reading of a library moves what is known of each game it lists. The rules alone: who
/// reads, and what is kept, is the library service's.</summary>
public static class LibraryReadings
{
    /// <summary>What one game a reading lists does to what is known of it.</summary>
    /// <param name="item">The game, as the reading lists it.</param>
    /// <param name="entry">Its store entry in the catalogue.</param>
    /// <param name="current">What was known of it through this account; null when the account never had it.</param>
    /// <param name="kept">Its store entry, as the catalogue held it before this reading; null when new.</param>
    /// <param name="takenAt">When the source answered.</param>
    /// <param name="snapshot">The reading's snapshot.</param>
    /// <param name="saysNoTime">True when the reading gives no time to any game: a store hiding the playtime,
    /// whose zeros are not totals to count from.</param>
    public static ReadItem Read(
        OwnedItem item, Guid entry, Ownership? current, StoreEntry? kept, DateTimeOffset takenAt, Guid snapshot, bool saysNoTime)
    {
        if (current is not null && current.AsOf > takenAt)
        {
            // Older than what is known: it is history. Its total is taken at its word, but for a zero that
            // says nothing (Known), and of what is known it may only tell the game was owned earlier than
            // thought. It renames nothing: a name is the latest the store gave.
            // Not safe yet for an import of the past: a reading in order that said nothing wrote the total
            // carried over as known, so a late one before it with a greater total has its growth counted
            // twice, once from the reading before and once more from the carried total. Only a clock
            // going back records late today.
            return new ReadItem(
                new Observation(entry, item.Playtime, item.LastPlayedAt, Known(item.Playtime, current.Playtime, saysNoTime), item.RecentPlaytime),
                takenAt < current.FirstSeenAt ? current with { FirstSeenAt = takenAt } : null,
                null);
        }

        var updated = Updated(current, item, entry, takenAt, snapshot);
        return new ReadItem(
            new Observation(entry, item.Playtime, item.LastPlayedAt, Known(updated.Playtime, current?.Playtime, saysNoTime), item.RecentPlaytime),
            updated,
            item.Name is not null && kept is not null && kept.Name != item.Name ? new StoreEntryRename(kept.Id, item.Name) : null);
    }

    /// <summary>What is known of a game after a reading at least as recent as the last one. An answer
    /// may be poorer than the one before (a profile made private, a store having a bad day): what it
    /// does not say is kept, and a playtime of zero is taken as not said when one is known. A playtime
    /// that goes down without reaching zero is the store correcting itself, and is taken. A game
    /// listed is no longer missing, unless a complete reading left it out more recently than this
    /// one: a reading that arrives late does not undo what is known since. Listing a game never
    /// brings it back into a library its owner took it out of: it is noted as listed again, since the
    /// earliest reading that did after it was taken out, and the owner decides.
    /// <para>One date cannot say both "since the earliest reading that left it out" and "since it was
    /// last listed": readings that arrive out of order, between two that left the game out, may clear
    /// the note or date it wrongly, until the next complete reading sets it again. Nothing reads the
    /// past yet.</para></summary>
    private static Ownership Updated(Ownership? current, OwnedItem item, Guid entry, DateTimeOffset takenAt, Guid snapshot)
    {
        var silent = item.Playtime is null || (item.Playtime == TimeSpan.Zero && current?.Playtime > TimeSpan.Zero);
        var firstSeen = current is not null && current.FirstSeenAt < takenAt ? current.FirstSeenAt : takenAt;
        var goneSince = current?.UnlistedSince;
        var missingSince = current?.MissingSince > takenAt ? current.MissingSince : null;

        // A reading from before its owner took the game out tells them nothing new: no notice.
        DateTimeOffset? listedAgainSince = goneSince is null || missingSince is not null
            ? null
            : current?.ListedAgainSince ?? (takenAt >= goneSince ? takenAt : null);
        return new Ownership(
            entry,
            silent ? current?.Playtime : item.Playtime,
            item.LastPlayedAt ?? current?.LastPlayedAt,
            firstSeen,
            takenAt,
            snapshot,
            goneSince is null && missingSince is null ? item.RecentPlaytime : null,
            goneSince,
            missingSince,
            listedAgainSince,
            current?.NoticeDismissedAt);
    }

    /// <summary>The total a reading leaves known, for the history: <paramref name="total"/>, unless it is
    /// a zero that says nothing. A zero where a total is known is a poor answer, whenever the reading was
    /// taken: one that arrives late is no more to be believed than one that arrives in order. A zero in a
    /// reading that gives no time to any game is the store hiding the playtime. A zero beside games that
    /// have a total is a game never launched, and is where its count starts.</summary>
    private static TimeSpan? Known(TimeSpan? total, TimeSpan? before, bool saysNoTime) =>
        total == TimeSpan.Zero && (before > TimeSpan.Zero || saysNoTime) ? null : total;
}
