using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Recordings;
using BowlBuster.Simulation;

namespace BowlBuster.Cli;

/// <summary>
/// A simulated chain as <c>chain --json</c> prints it.
/// </summary>
internal sealed record ChainOutput(string Chain, int K, string Catalog, IReadOnlyList<string> Recordings, IReadOnlyList<ChainOutput.PhaseOutput> Phases)
{
    public static ChainOutput Of(Chain chain, IReadOnlyList<PhaseResult> phases, RecordingFolder folder, RuleCatalog rules, Classifier classifier) =>
        new(chain.ToString(), chain.K, rules.Hash, folder.RecordingIds, [.. phases.Select(phase => PhaseOutput.Of(phase, classifier))]);

    internal sealed record PhaseOutput(Phase TargetPhase, int? OriginLoad, IReadOnlyList<LoadOutput> Loads, IReadOnlyList<MissingOutput> Missing, HeapExhaustion? Exhausted)
    {
        public static PhaseOutput Of(PhaseResult phase, Classifier classifier) => new(
            phase.TargetPhase,
            phase.OriginLoad?.Value,
            [.. phase.Result.Loads.Select(load => LoadOutput.Of(load, classifier))],
            [.. phase.Result.Missing.Select(static request => new MissingOutput(request.Key.Scene, request.Key.Costumes.Spongebob, request.Key.Costumes.Patrick, request.Load?.Value))],
            phase.Result.Exhausted);
    }

    internal sealed record LoadOutput(
        int Position, int Load, string? Scene, string? Spongebob, string? Patrick, SourceOutput? Source, LoadStatus Status, uint? Sphere, LandingResult? Landing)
    {
        public static LoadOutput Of(SimulatedLoad load, Classifier classifier)
        {
            LoadKey? key = load.Source?.Load.Key;
            return new(
                load.Position,
                load.Load.Value,
                key?.Scene,
                key?.Costumes.Spongebob,
                key?.Costumes.Patrick,
                load.Source is { } source ? new SourceOutput(source.RecordingId, source.Segment, source.Number.Value) : null,
                load.Status,
                load.Sphere?.Address,
                load.Landing is { } landing ? LandingResult.Of(classifier.Classify(landing, key!.Value.Scene)) : null);
        }
    }

    internal sealed record SourceOutput(string Recording, int Segment, int Load);

    internal sealed record MissingOutput(string Scene, string? Spongebob, string? Patrick, int? Load);
}
