using EvilHop.Common;
using System.Globalization;

namespace BowlBuster.Platforms;

/// <summary>
/// Object names the game builds by putting a number in a pattern, so it can look each one up.
/// </summary>
/// <param name="Pattern">The pattern, as a composite format string.</param>
/// <param name="Count">How many names there are. They are numbered from 1.</param>
public sealed record NumberedNames(string Pattern, int Count)
{
    /// <summary>
    /// The IDs the names hash to.
    /// </summary>
    public IReadOnlySet<uint> Ids => field ??= Enumerable
        .Range(1, Count)
        .Select(number => AssetId.FromName(string.Format(CultureInfo.InvariantCulture, Pattern, number)).Value)
        .ToHashSet();
}
