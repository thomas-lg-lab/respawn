using System.ComponentModel.DataAnnotations;

namespace Respawn.SharedKernel;

/// <summary>
/// A list of words from the query, each one of <see cref="Words"/>; absent, it is valid. The host's description
/// lists the words on the items, as it does for a field checked by <see cref="AllowedValuesAttribute"/>, so the
/// front's types say them rather than any string.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
public sealed class EachOfAttribute(params string[] words) : ValidationAttribute
{
    public IReadOnlyList<string> Words { get; } = words;

    public override bool IsValid(object? value) =>
        value is null || (value is IEnumerable<string> said && said.All(word => Words.Contains(word, StringComparer.Ordinal)));

    public override string FormatErrorMessage(string name) => $"Each {name} is one of {string.Join(", ", Words)}.";
}
