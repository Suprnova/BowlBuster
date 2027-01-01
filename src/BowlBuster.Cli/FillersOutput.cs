using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Search;
using BowlBuster.Simulation;

namespace BowlBuster.Cli;

/// <summary>
/// A chain's rated fillers as <c>fillers --json</c> prints them.
/// </summary>
internal sealed record FillersOutput(string Chain, int K, string Catalog, IReadOnlyList<string> Recordings, IReadOnlyList<FillersOutput.PhaseOutput> Phases)
{
    public static FillersOutput Of(Chain chain, IReadOnlyList<FillerPhase> phases, RecordingFolder folder, RuleCatalog rules) =>
        new(chain.ToString(), chain.K, rules.Hash, folder.RecordingIds, [.. phases.Select(PhaseOutput.Of)]);

    internal sealed record PhaseOutput(Phase TargetPhase, IReadOnlyList<PositionOutput> Positions)
    {
        public static PhaseOutput Of(FillerPhase phase) => new(phase.TargetPhase, [.. phase.Positions.Select(PositionOutput.Of)]);
    }

    internal sealed record PositionOutput(int Position, IReadOnlyList<LevelOutput> Levels)
    {
        public static PositionOutput Of(FillerPosition position) => new(position.Position, [.. position.Levels.Select(LevelOutput.Of)]);
    }

    internal sealed record LevelOutput(string Scene, LandingRating Rating, bool ShiftsSave, LandingResult Landing)
    {
        public static LevelOutput Of(RatedFiller filler) => new(filler.Scene, filler.Rating, filler.ShiftsSave, filler.Landing);
    }
}
