using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Search;
using BowlBuster.Simulation;

namespace BowlBuster.Sweeps;

/// <summary>
/// Finds the chains of a stored sweep whose target landing matches a query, and simulates those it gives.
/// </summary>
/// <param name="stored">The sweep.</param>
/// <param name="profile">The platform's constants.</param>
/// <param name="simulator">Makes a simulator over the recordings. Each thread has its own.</param>
/// <param name="classifier">Classifies the landings simulated, by the catalog <paramref name="stored"/> reads with.</param>
public sealed class SweepSearch(StoredSweep stored, PlatformProfile profile, Func<ChainSimulator> simulator, Classifier classifier)
{
    /// <summary>
    /// Searches the targets that are stored, whether or not what is stored still holds.
    /// </summary>
    /// <inheritdoc cref="StoredSweep.Find" path="/param"/>
    /// <returns>The chains.</returns>
    public SweepFindings Find(SweepQuery query, IReadOnlyCollection<LoadKey> origins, IReadOnlyCollection<LoadKey> targets, int? maxLoads, int limit)
    {
        StoredFindings found = stored.Find(query, origins, targets, maxLoads, limit);
        Func<StoredRuling, Ruling, bool> selects = query.Selector(stored.Catalog);

        using ThreadLocal<ChainSimulator> simulators = new(simulator);
        (FoundChain Chain, bool Differs)[] chains = [.. found.Shortest.AsParallel().AsOrdered().Select(chain => Simulate(simulators.Value!, chain, selects))];

        return new SweepFindings(
            found.Total,
            [.. chains.Select(static chain => chain.Chain)],
            [.. chains.Where(static chain => chain.Differs).Select(static chain => chain.Chain.Chain)]);
    }

    private (FoundChain Chain, bool Differs) Simulate(ChainSimulator worker, StoredChain found, Func<StoredRuling, Ruling, bool> selects)
    {
        (FoundLanding Landing, StoredRuling[] Stored)[] landings =
        [
            .. worker.SimulatePhases(found.Chain, static scene => scene)
                .Where(static phase => phase.Result is { IsComplete: true, Loads: [.., { Landing: not null }] })
                .Select(phase =>
                {
                    LandingClassification classification = classifier.Classify(phase.Result.Loads[^1].Landing!, found.Chain.Target.Level);
                    StoredRuling[] rulings = [.. StoredRuling.Of(classification, profile)];
                    return (new FoundLanding(phase.TargetPhase, classification, [.. Matches(classification, rulings, selects)]), rulings);
                }),
        ];

        bool same = found.Landings.Select(static landing => landing.Sphere).SequenceEqual(landings.Select(static landing => landing.Landing.Classification.Landing.Sphere.Address))
            && found.Landings.Zip(landings).All(static pair =>
                pair.First.Stored.Select(static ruling => ruling.ToJson()).SequenceEqual(pair.Second.Stored.Select(static ruling => ruling.ToJson())));
        return (new FoundChain(found.Chain, [.. landings.Select(static landing => landing.Landing)]), !same);
    }

    private static IEnumerable<LandingMatch> Matches(LandingClassification classification, IEnumerable<StoredRuling> rulings, Func<StoredRuling, Ruling, bool> selects)
    {
        IEnumerable<FieldClassification?> fields = classification.Fields.SelectMany(static field => field.Affected.Prepend(field)).Prepend(null);

        return fields.Zip(rulings)
            .Select(ruling => (Field: ruling.First, Stored: ruling.Second, Ruling: (Ruling?)ruling.First ?? classification.Render))
            .Where(ruling => selects(ruling.Stored, ruling.Ruling))
            .Select(static ruling => new LandingMatch(ruling.Stored.Name, ruling.Field));
    }
}

/// <summary>
/// What a <see cref="SweepSearch"/> found.
/// </summary>
/// <param name="Total">How many chains match, each an origin, a target and a length, on any phase.</param>
/// <param name="Shortest">The shortest of them, simulated.</param>
/// <param name="Differing">Those of <paramref name="Shortest"/> that no longer land as the sweep stored: none unless what is stored is stale.</param>
public sealed record SweepFindings(int Total, IReadOnlyList<FoundChain> Shortest, IReadOnlyList<Chain> Differing);
