using BowlBuster.Catalog;
using BowlBuster.Simulation;

namespace BowlBuster.Cli;

/// <summary>
/// Prints what a simulation ran with.
/// </summary>
internal static class RunInputs
{
    public static void Write(RuleCatalog rules, RecordingFolder folder, DirectoryInfo recordings, DirectoryInfo? disc, TextWriter output)
    {
        output.WriteLine($"catalog     {rules.Hash}");
        output.WriteLine($"recordings  {folder.RecordingIds.Count} from {recordings.FullName}{LeftOut(folder.LeftOut)}");
        output.WriteLine($"disc        {disc?.FullName ?? "none, so assets print by their IDs"}");
    }

    private static string LeftOut(IReadOnlyList<LeftOutRecording> recordings) => recordings is [] ? "" : $"; left out {string.Join(", ", recordings
        .GroupBy(static recording => recording.Reason)
        .OrderBy(static group => group.Key)
        .Select(static group => $"{group.Count()} {Describe(group.Key)}"))}";

    private static string Describe(LeftOutReason reason) => reason switch
    {
        LeftOutReason.Unreadable => "unreadable or incomplete",
        LeftOutReason.NoHeapLog => "with no heap log",
        LeftOutReason.OtherDisc => "from another disc",
        LeftOutReason.Rejected => "rejected by replay",
        LeftOutReason.Duplicate => "with an ID already used",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
