using BowlBuster.Classification;
using System.Runtime.CompilerServices;

namespace BowlBuster.Tests.Classification.Snapshots;

/// <summary>
/// Where the committed fixtures and their results are.
/// </summary>
internal static class FixtureFiles
{
    public static string Landings { get; } = Path.Combine(AppContext.BaseDirectory, "Classification", "Snapshots", "Landings");

    public static string Results { get; } = Path.Combine(AppContext.BaseDirectory, "Classification", "Snapshots", "Results");

    /// <summary>The folders in the repository, which a test that writes them needs.</summary>
    public static (string Landings, string Results) Source([CallerFilePath] string file = "") =>
        (Path.Combine(Path.GetDirectoryName(file)!, "Landings"), Path.Combine(Path.GetDirectoryName(file)!, "Results"));

    public static IEnumerable<string> Names(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json").Select(static file => Path.GetFileNameWithoutExtension(file)!).Order(StringComparer.Ordinal) : [];

    public static string In(string folder, string name) => Path.Combine(folder, name + ".json");

    /// <summary>The rule outcomes a landing has, as fixtures are named for them.</summary>
    public static IEnumerable<string> Outcomes(LandingResult result) => result.Fields
        .SelectMany(static field => field.Affected.Prepend(field))
        .Prepend<RulingResult>(result.Render)
        .Where(static ruling => ruling.Rule is not null && ruling.Outcome is not null)
        .Select(static ruling => $"{ruling.Rule}.{ruling.Outcome}")
        .Distinct();
}
