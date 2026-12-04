namespace Respawn.Games.Tests;

/// <summary>What one game of a reading does to what is known of it, alone, without the app: the rules the
/// library service applies to each game a reading lists.</summary>
public sealed class LibraryReadingTests
{
    private static readonly DateTimeOffset Then = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Entry = Guid.CreateVersion7();
    private static readonly Guid Snapshot = Guid.CreateVersion7();

    /// <summary>What was known of the game: three hours, first seen and last read at <see cref="Then"/>.</summary>
    private static readonly Ownership Known = new(Entry, TimeSpan.FromHours(3), Then.AddDays(-2), Then, Then, Guid.CreateVersion7());

    [Fact]
    public void A_game_never_had_is_owned_from_the_reading_and_takes_the_store_s_name()
    {
        var item = new OwnedItem("10", "New Name", TimeSpan.FromHours(1), Then.AddHours(-1), TimeSpan.FromMinutes(30));
        var kept = new StoreEntry(Entry, "Old Name");

        var read = LibraryReadings.Read(item, Entry, current: null, kept, Then, Snapshot, saysNoTime: false);

        Assert.Equal(new Observation(Entry, TimeSpan.FromHours(1), Then.AddHours(-1), TimeSpan.FromHours(1), TimeSpan.FromMinutes(30)), read.Said);
        Assert.Equal(new Ownership(Entry, TimeSpan.FromHours(1), Then.AddHours(-1), Then, Then, Snapshot, TimeSpan.FromMinutes(30)), read.Owned);
        Assert.Equal(new StoreEntryRename(Entry, "New Name"), read.Rename);

        // The same name, no name, or an entry the catalogue just made: nothing to rename.
        Assert.Null(LibraryReadings.Read(item with { Name = "Old Name" }, Entry, null, kept, Then, Snapshot, false).Rename);
        Assert.Null(LibraryReadings.Read(item with { Name = null }, Entry, null, kept, Then, Snapshot, false).Rename);
        Assert.Null(LibraryReadings.Read(item, Entry, null, kept: null, Then, Snapshot, false).Rename);
    }

    [Fact]
    public void A_later_reading_keeps_what_it_does_not_say()
    {
        // A zero where three hours are known says nothing: the total stays, and the history still knows it.
        var later = Then.AddDays(1);
        var read = LibraryReadings.Read(new OwnedItem("10", null, TimeSpan.Zero, null), Entry, Known, null, later, Snapshot, false);

        Assert.Equal(new Observation(Entry, TimeSpan.Zero, null, TimeSpan.FromHours(3), null), read.Said);
        Assert.Equal(Known with { AsOf = later, SnapshotId = Snapshot }, read.Owned);
        Assert.Null(read.Rename);
    }

    [Fact]
    public void A_zero_in_a_reading_that_gives_no_time_is_not_a_total()
    {
        var item = new OwnedItem("10", null, TimeSpan.Zero, null);

        Assert.Null(LibraryReadings.Read(item, Entry, null, null, Then, Snapshot, saysNoTime: true).Said.KnownPlaytime);
        Assert.Equal(TimeSpan.Zero, LibraryReadings.Read(item, Entry, null, null, Then, Snapshot, saysNoTime: false).Said.KnownPlaytime);
    }

    [Fact]
    public void An_older_reading_is_history_and_may_only_tell_the_game_was_owned_earlier()
    {
        var item = new OwnedItem("10", "Older Name", TimeSpan.FromHours(2), Then.AddDays(-3));

        // Its total is taken at its word for the history; what is known stays, and its name is not taken.
        var earlier = LibraryReadings.Read(item, Entry, Known, new StoreEntry(Entry, "Name"), Then.AddDays(-1), Snapshot, false);
        Assert.Equal(new Observation(Entry, TimeSpan.FromHours(2), Then.AddDays(-3), TimeSpan.FromHours(2), null), earlier.Said);
        Assert.Equal(Known with { FirstSeenAt = Then.AddDays(-1) }, earlier.Owned);
        Assert.Null(earlier.Rename);

        // Seen first before it, and a zero that says nothing: nothing changes, and the history knows no total.
        var seenEarlier = Known with { FirstSeenAt = Then.AddDays(-5) };
        var poor = LibraryReadings.Read(item with { Playtime = TimeSpan.Zero }, Entry, seenEarlier, null, Then.AddDays(-1), Snapshot, false);
        Assert.Null(poor.Owned);
        Assert.Null(poor.Said.KnownPlaytime);
    }
}
