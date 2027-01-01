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
        new(chain.ToString(), chain.K, rules.Hash, folder.RecordingIds, [.. phases.Zip(plans, PhaseOutput.Of)]);

    internal sealed record PhaseOutput(Phase TargetPhase, PlanOutput? Plan, IReadOnlyList<PositionOutput> Positions)
    {
        public static PhaseOutput Of(FillerPhase phase, FillerPlan? plan) => new(phase.TargetPhase, plan is null ? null : PlanOutput.Of(plan), [.. phase.Positions.Select(PositionOutput.Of)]);
    }

    internal sealed record PlanOutput(string? Chain, int Switches, int? StoppedAt, IReadOnlyList<PositionOutput> Positions)
    {
        public static PlanOutput Of(FillerPlan plan) =>
            new(plan.Chain?.ToString(), plan.Switches, plan.StoppedAt, [.. plan.Fillers.Select(static filler => new PositionOutput(filler.Position, [LevelOutput.Of(filler)]))]);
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
