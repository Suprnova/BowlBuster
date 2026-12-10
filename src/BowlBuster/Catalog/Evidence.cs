using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BowlBuster.Catalog;

/// <summary>
/// What backs an outcome, as the catalog writes it: <c>run &lt;id&gt;</c>, <c>recording &lt;id&gt;</c>, or
/// <c>exe &lt;platform&gt; &lt;address&gt;: &lt;what the code there shows&gt;</c>.
/// </summary>
public abstract partial record Evidence
{
    /// <summary>
    /// Reads one piece of evidence.
    /// </summary>
    /// <param name="text">The evidence as the catalog writes it.</param>
    /// <param name="evidence">The evidence, when <paramref name="text"/> is well formed.</param>
    /// <returns><see langword="true"/> when <paramref name="text"/> is well formed.</returns>
    public static bool TryParse(string text, [NotNullWhen(true)] out Evidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(text);
        evidence = Run().Match(text) is { Success: true } run ? new RunEvidence(run.Groups[1].Value)
            : Recording().Match(text) is { Success: true } recording ? new RecordingEvidence(recording.Groups[1].Value)
            : Executable().Match(text) is { Success: true } exe
                ? new ExecutableEvidence(exe.Groups[1].Value, uint.Parse(exe.Groups[2].Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture), exe.Groups[3].Value)
            : null;
        return evidence is not null;
    }

    [GeneratedRegex(@"^run (\S+)$")]
    private static partial Regex Run();

    [GeneratedRegex(@"^recording (\S+)$")]
    private static partial Regex Recording();

    [GeneratedRegex(@"^exe (\S+) 0x([0-9A-Fa-f]{1,8}): (\S.*)$")]
    private static partial Regex Executable();
}

/// <summary>
/// A BowlBuster harness result that shows the outcome.
/// </summary>
/// <param name="Run">The run's ID.</param>
public sealed record RunEvidence(string Run) : Evidence;

/// <summary>
/// A route recorded by hand and kept, which shows the outcome.
/// </summary>
/// <param name="Recording">The recording's ID.</param>
public sealed record RecordingEvidence(string Recording) : Evidence;

/// <summary>
/// A reading of the executable that shows the outcome.
/// </summary>
/// <param name="Platform">The platform whose executable was read.</param>
/// <param name="Address">The address the reading is about.</param>
/// <param name="Shows">What the code there shows.</param>
public sealed record ExecutableEvidence(string Platform, uint Address, string Shows) : Evidence;
