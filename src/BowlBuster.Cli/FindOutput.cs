using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Search;
using BowlBuster.Simulation;
using BowlBuster.Sweeps;
using System.Text.Json.Serialization;

namespace BowlBuster.Cli;

/// <summary>
/// A search's result as <c>find --json</c> prints it, with what it covered.
/// </summary>
internal sealed record FindOutput(
    IReadOnlyList<string> Hypotheses, int MaxLoads, int Origins, IReadOnlyList<string> Targets, string Catalog, IReadOnlyList<string> Recordings, IReadOnlyList<FindOutput.ChainOutput> Chains)
{
    public static FindOutput Of(IReadOnlyList<string> hypotheses, int maxLoads, int origins, IReadOnlyList<string> targets, IReadOnlyList<FoundChain> found, IReadOnlyList<IReadOnlyList<FillerPlan>?> plans, RecordingFolder folder, RuleCatalog rules) =>
        new(hypotheses, maxLoads, origins, targets, rules.Hash, folder.RecordingIds, [.. found.Zip(plans, (chain, plan) => ChainOutput.Of(chain, plan, rules.Vocabulary))]);

    /// <summary>
    /// A search of the stored sweep as <c>find --json</c> prints it, with what it covered and anything stale it read.
    /// </summary>
    internal sealed record OfSweep(
        SweepQuery Query, int? MaxLoads, IReadOnlyList<string> Origins, IReadOnlyList<string> Targets, string Catalog, IReadOnlyList<string>? Recordings,
        IReadOnlyList<string> Stale, IReadOnlyList<string> Differing, int Total, IReadOnlyList<ChainOutput> Chains);

    internal sealed record ChainOutput(string Chain, int K, IReadOnlyList<LandingOutput> Landings, IReadOnlyList<PlanOutput>? Plans)
    {
        public static ChainOutput Of(FoundChain found, IReadOnlyList<FillerPlan>? plans, Vocabulary vocabulary) => new(
            PlanText.Readable(found.Chain, vocabulary).ToString(),
            found.Chain.K,
            [.. found.Landings.Select(LandingOutput.Of)],
            plans is null ? null : [.. plans.Select(plan => PlanOutput.Of(plan, vocabulary))]);

        public static ChainOutput Of(StoredChain found, Vocabulary vocabulary) =>
            new(PlanText.Readable(found.Chain, vocabulary).ToString(), found.Chain.K, [.. found.Landings.Select(LandingOutput.Of)], null);
    }

    /// <summary>
    /// A landing, whole when it was simulated and as its stored rulings when it wasn't.
    /// </summary>
    internal sealed record LandingOutput(
        Phase TargetPhase, IReadOnlyList<string> Matches, LandingResult? Landing, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StoredRuling>? Stored = null)
    {
        public static LandingOutput Of(StoredChainLanding found) =>
            new(found.Phase, [.. found.Matches.Select(static match => match.Name).Distinct()], null, found.Stored);

        public static LandingOutput Of(FoundLanding found) =>
            new(found.Phase, [.. found.Matches.Select(static match => match.Name).Distinct()], LandingResult.Of(found.Classification));
    }
}
