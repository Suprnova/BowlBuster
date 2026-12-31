using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Search;
using BowlBuster.Simulation;

namespace BowlBuster.Cli;

/// <summary>
/// A search's result as <c>find --json</c> prints it, with what it covered.
/// </summary>
internal sealed record FindOutput(
    IReadOnlyList<string> Hypotheses, int MaxLoads, int Origins, IReadOnlyList<string> Targets, string Catalog, IReadOnlyList<string> Recordings, IReadOnlyList<FindOutput.ChainOutput> Chains)
{
    public static FindOutput Of(IReadOnlyList<string> hypotheses, int maxLoads, int origins, IReadOnlyList<string> targets, IReadOnlyList<FoundChain> found, RecordingFolder folder, RuleCatalog rules) =>
        new(hypotheses, maxLoads, origins, targets, rules.Hash, folder.RecordingIds, [.. found.Select(ChainOutput.Of)]);

    internal sealed record ChainOutput(string Chain, int K, IReadOnlyList<LandingOutput> Landings)
    {
        public static ChainOutput Of(FoundChain found) => new(found.Chain.ToString(), found.Chain.K, [.. found.Landings.Select(LandingOutput.Of)]);
    }

    internal sealed record LandingOutput(Phase TargetPhase, IReadOnlyList<string> Matches, LandingResult Landing)
    {
        public static LandingOutput Of(FoundLanding found) =>
            new(found.Phase, [.. found.Matches.Select(static match => match.Hypothesis.Id).Distinct()], LandingResult.Of(found.Classification));
    }
}
