using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Respawn.Accounts;

/// <summary>What a display name may be, whoever gives it: its owner, at registration or later, or the
/// provider an account is created through. The other members read it, so it has something to see, and
/// nothing that breaks or reverses the text around it.</summary>
public static partial class DisplayNameRule
{
    public const int MaxLength = 100;

    /// <summary>The name of an account whose provider gives none that may be shown.</summary>
    private const string Default = "Player";

    /// <summary>Whether a name, without the spaces around it, may be kept.</summary>
    public static bool Allows(string name) =>
        name.Length <= MaxLength && !name.Any(IsRefused) && name.EnumerateRunes().Any(IsVisible);

    /// <summary>The first of the names a provider gives that may be shown, without the characters a name may
    /// not have. Never an address, which was given to the instance and not to its members: some providers
    /// send it as the name, or as the user name, when they have no better one.</summary>
    internal static string FromProvider(IEnumerable<string> names) =>
        names.Select(Clean).FirstOrDefault(name => !HoldsAddress().IsMatch(name) && Allows(name)) ?? Default;

    private static string Clean(string name)
    {
        var kept = string.Concat(name.Where(c => char.IsWhiteSpace(c) || !IsRefused(c)).Select(c => IsRefused(c) ? ' ' : c)).Trim();
        // An address cut short would no longer be read as one.
        return HoldsAddress().IsMatch(kept) ? kept : Cut(kept, MaxLength);
    }

    // PostgreSQL refuses a NUL. The embeddings, overrides and isolates (U+202A to U+202E, U+2066 to U+2069)
    // reverse what is written after the name; the zero-width joiner stays, since emoji are made with it.
    private static bool IsRefused(char c) =>
        char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

    // The Hangul fillers are letters and the blank Braille pattern a symbol, yet each draws nothing.
    private static bool IsVisible(Rune rune) =>
        rune.Value is not (0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800)
        && Rune.GetUnicodeCategory(rune) is not (
            UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.SpaceSeparator
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.OtherNotAssigned);

    /// <summary>A text cut to at most <paramref name="max"/> UTF-16 units, on a whole character: a
    /// character outside the first plane is two units, and keeping the first alone leaves a text that
    /// is no UTF-8, which PostgreSQL refuses.</summary>
    private static string Cut(string text, int max) =>
        text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];

    // Looser than the shape a registration asks for: an address with no dot (ada@localhost) or written
    // within a name (Ada <ada@example.org>) is one that leaks all the same.
    [GeneratedRegex(@"[^@\s]@[^@\s]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HoldsAddress();
}
