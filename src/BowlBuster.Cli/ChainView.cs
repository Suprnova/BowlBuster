using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Simulation;

namespace BowlBuster.Cli;

/// <summary>
/// Prints a simulated chain as text: what it ran with, then every load on each phase of the target.
/// </summary>
internal sealed class ChainView(PlatformProfile profile, RuleCatalog rules, Classifier classifier, Detail detail, TextWriter output)
{
    private readonly LandingView landings = new(profile, rules.Vocabulary, detail);

    public void Write(Chain chain, IReadOnlyList<PhaseResult> phases, RecordingFolder folder, DirectoryInfo recordings, DirectoryInfo? disc)
    {
        output.WriteLine(chain);
        output.WriteLine($"catalog     {rules.Hash}");
        output.WriteLine($"recordings  {folder.RecordingIds.Count} from {recordings.FullName}{LeftOut(folder.LeftOut)}");
        output.WriteLine($"disc        {disc?.FullName ?? "none, so assets print by their IDs"}");

        foreach (PhaseResult phase in phases.Where(static phase => phase.Result.Loads.Count > 0))
        {
            output.WriteLine();
            output.WriteLine($"Target on the {PhaseSet.Ordinal(phase.TargetPhase)} load");
            for (int position = 0; position < phase.Result.Loads.Count; position++)
            {
                if (phase.Result.Loads[position].Source is { } source)
                {
                    Write(phase.Result.Loads[position], source);
                    continue;
                }

                SimulatedLoad[] unnamed = [.. phase.Result.Loads.Skip(position).TakeWhile(static load => load.Source is null)];
                WriteUnnamed(unnamed);
                position += unnamed.Length - 1;
            }
        }
    }

    private void WriteUnnamed(SimulatedLoad[] fillers)
    {
        (SimulatedLoad first, SimulatedLoad last) = (fillers[0], fillers[^1]);
        output.WriteLine();
        output.WriteLine($"{new FillerStep(null, fillers.Length)} · {Span("position", first.Position, last.Position)} · {Span("load", first.Load.Value, last.Load.Value)} · not checked: name the levels to see their landings");
    }

    private static string Span(string name, int first, int last) => first == last ? $"{name} {first}" : $"{name}s {first} to {last}";

    private void Write(SimulatedLoad load, LoadSource source)
    {
        output.WriteLine();
        output.WriteLine(string.Join(" · ", Heading(load, source.Load.Key)));
        if (detail is Detail.Full) output.WriteLine($"replayed from {source.RecordingId}, segment {source.Segment}, {source.Number}");
        if (load.Landing is { } landing) landings.Write(classifier.Classify(landing, source.Load.Key.Scene), output);
    }

    private IEnumerable<string> Heading(SimulatedLoad load, LoadKey key)
    {
        (string scene, Costumes costumes) = key;
        string level = rules.Vocabulary.ResolveLevel(scene);

        return
        [
            level == scene ? scene : $"{level} ({scene})",
            $"position {load.Position}",
            $"{load.Load}",
            .. costumes.IsEmpty ? Array.Empty<string>() : [$"{costumes}"],
            load.Status switch
            {
                LoadStatus.Landed => $"S = 0x{load.Sphere!.Value.Address:X8}",
                LoadStatus.SetsSphere => $"sets S to 0x{load.Sphere!.Value.Address:X8}",
                LoadStatus.BeforeSphere => "no landing: no load has set S yet",
                _ => "no landing: the player is never drawn",
            },
        ];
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
