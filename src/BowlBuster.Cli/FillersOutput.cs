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
    public static FillersOutput Of(Chain chain, IReadOnlyList<FillerPhase> phases, IReadOnlyList<FillerPlan?> plans, RecordingFolder folder, RuleCatalog rules) =>
        new(chain.ToString(), chain.K, rules.Hash, folder.RecordingIds, [.. phases.Zip(plans, (phase, plan) => PhaseOutput.Of(phase, plan, rules.Vocabulary))]);

    internal sealed record PhaseOutput(Phase TargetPhase, PlanOutput? Plan, IReadOnlyList<PositionOutput> Positions)
    {
        public static PhaseOutput Of(FillerPhase phase, FillerPlan? plan, Vocabulary vocabulary) =>
            new(phase.TargetPhase, plan is null ? null : PlanOutput.Of(plan, vocabulary), [.. phase.Positions.Select(PositionOutput.Of)]);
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
