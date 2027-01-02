using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Recordings;
using BowlBuster.Search;
using BowlBuster.Simulation;

namespace BowlBuster.Sweeps;

/// <summary>
/// Finds the chains of a stored sweep whose target landing matches a query, simulating those it gives, and lists what
/// isn't known about its landings.
/// </summary>
/// <param name="folder">The folder the sweep is stored in.</param>
/// <param name="catalog">The catalog, which says what each stored outcome does.</param>
/// <param name="simulator">Makes a simulator over the recordings. Each thread has its own.</param>
/// <param name="classifier">Classifies the landings simulated.</param>
public sealed class SweepSearch(string folder, RuleCatalog catalog, Func<ChainSimulator> simulator, Classifier classifier)
{
    private const int FilesAtOnce = 4;
    private const int PhaseCount = 4;

    private readonly Dictionary<(string Rule, string Outcome), Ruling> outcomes = catalog.Outcomes.ToDictionary(
        static outcome => (outcome.Rule.Id, outcome.Outcome.Id),
        static outcome => new SweptRuling().Applying(outcome.Rule, outcome.Outcome));

    /// <summary>
    /// Searches the targets that are stored, whether or not what is stored still holds.
    /// </summary>
    /// <param name="query">What to find, with no <see cref="SweepQuery.Problems"/>.</param>
    /// <param name="origins">The origins a chain may start from.</param>
    /// <param name="targets">The targets, each with a file.</param>
    /// <param name="maxLoads">The most loads from an origin to a target, or <see langword="null"/> for as many as each was swept to.</param>
    /// <param name="limit">How many of the shortest chains to give.</param>
    /// <returns>The chains.</returns>
    public SweepFindings Find(SweepQuery query, IReadOnlyCollection<LoadKey> origins, IReadOnlyCollection<LoadKey> targets, int? maxLoads, int limit)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        Func<StoredRuling, Ruling, bool> selects = query.Selector(catalog);
        HashSet<LoadKey> wanted = [.. origins];
        (int Count, IReadOnlyList<Hit> Shortest)[] found =
        [
            .. targets
                .AsParallel()
                .AsOrdered()
                .WithDegreeOfParallelism(FilesAtOnce)
                .Select(target => Hits(SweepFile.Read(SweepFile.PathOf(folder, target)), query, selects, wanted, maxLoads ?? int.MaxValue, limit)),
        ];

        using ThreadLocal<ChainSimulator> simulators = new(simulator);
        (FoundChain Chain, bool Differs)[] chains =
        [
            .. found.SelectMany(static target => target.Shortest).OrderBy(static hit => hit.K).Take(limit)
                .AsParallel()
                .AsOrdered()
                .Select(hit => Simulate(simulators.Value!, hit, selects)),
        ];

        return new SweepFindings(
            found.Sum(static target => target.Count),
            [.. chains.Select(static chain => chain.Chain)],
            [.. chains.Where(static chain => chain.Differs).Select(static chain => chain.Chain.Chain)]);
    }

    /// <summary>
    /// Lists everything that isn't known about the landings stored, suspected crashes included.
    /// </summary>
    /// <param name="targets">The targets, each with a file.</param>
    /// <returns>Each unknown once, the one most landings have first.</returns>
    public IReadOnlyList<SweptUnknown> Unknowns(IReadOnlyCollection<LoadKey> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        return
        [
            .. targets
                .AsParallel()
                .AsOrdered()
                .WithDegreeOfParallelism(FilesAtOnce)
                .SelectMany(target => UnknownsOf(SweepFile.Read(SweepFile.PathOf(folder, target))))
                .AsEnumerable()
                .GroupBy(static found => found.Unknown)
                .Select(static same => new SweptUnknown(
                    same.Key,
                    same.Sum(static found => found.Landings),
                    same.Select(static found => found.FirstScene).Order(StringComparer.Ordinal).First(),
                    same.MinBy(static found => found.Shortest.K)!.Shortest))
                .OrderByDescending(static unknown => unknown.Landings),
        ];
    }

    private IReadOnlyList<SweptUnknown> UnknownsOf(SweptTarget swept)
    {
        List<UnknownResult> unknowns = [];
        Dictionary<UnknownResult, int> numbers = [];
        int[] unknownOf = [.. swept.Rulings.Select(json => Resolve(StoredRuling.FromJson(json)).Unknown is { } unknown ? Number(unknown) : -1)];

        long[] landings = new long[unknowns.Count];
        long[] lastCounted = new long[unknowns.Count];
        (int K, Phase Phase, LoadKey Origin)[] shortest = new (int, Phase, LoadKey)[unknowns.Count];
        long current = 0;

        foreach ((SweptOrigin origin, IReadOnlyList<StoredLanding?> stored) in swept.Header.Origins.Zip(swept.Landings))
            foreach ((int index, StoredLanding? landing) in stored.Index())
            {
                current++;
                foreach (int ruling in landing?.Rulings ?? [])
                {
                    int unknown = unknownOf[ruling];
                    if (unknown < 0 || lastCounted[unknown] == current) continue;

                    lastCounted[unknown] = current;
                    landings[unknown]++;
                    int k = (index / PhaseCount) + 1;
                    if (shortest[unknown].K is 0 || k < shortest[unknown].K) shortest[unknown] = (k, (Phase)((index % PhaseCount) + 1), origin.Origin);
                }
            }

        return
        [
            .. unknowns.Index().Where(unknown => landings[unknown.Index] > 0).Select(unknown =>
            {
                (int k, Phase phase, LoadKey origin) = shortest[unknown.Index];
                Chain shape = LandingSearch.Shape(origin, swept.Header.Target, k);
                return new SweptUnknown(unknown.Item, landings[unknown.Index], swept.Header.Target.Scene, new Chain(null, shape.Origin, shape.Fillers, shape.Target, new PhaseSet(phase)));
            }),
        ];

        int Number(UnknownResult unknown)
        {
            if (numbers.TryGetValue(unknown, out int number)) return number;

            unknowns.Add(unknown);
            return numbers[unknown] = unknowns.Count - 1;
        }
    }

    private (int Count, IReadOnlyList<Hit> Shortest) Hits(
        SweptTarget swept, SweepQuery query, Func<StoredRuling, Ruling, bool> selects, HashSet<LoadKey> origins, int maxLoads, int limit)
    {
        bool[] selected = new bool[swept.Rulings.Count];
        bool[] ruledOut = new bool[swept.Rulings.Count];
        foreach ((int index, string json) in swept.Rulings.Index())
        {
            StoredRuling stored = StoredRuling.FromJson(json);
            Ruling ruling = Resolve(stored);
            selected[index] = selects(stored, ruling);
            ruledOut[index] = query.RulesOut(ruling);
        }

        bool IsHit(StoredLanding? landing) => landing is not null && landing.Rulings.Any(ruling => selected[ruling]) && !landing.Rulings.Any(ruling => ruledOut[ruling]);

        (LoadKey Key, int MaxLoads, IReadOnlyList<StoredLanding?> Landings)[] wanted =
        [
            .. swept.Header.Origins.Zip(swept.Landings)
                .Where(origin => origins.Contains(origin.First.Origin))
                .Select(origin => (origin.First.Origin, Math.Min(origin.First.MaxLoads, maxLoads), origin.Second)),
        ];

        int count = 0;
        List<Hit> shortest = [];
        for (int k = 1; k <= wanted.Select(static origin => origin.MaxLoads).DefaultIfEmpty().Max(); k++)
            foreach ((LoadKey origin, int depth, IReadOnlyList<StoredLanding?> landings) in wanted)
            {
                if (k > depth) continue;

                (Phase Phase, StoredLanding Landing)[] hits =
                [
                    .. Enumerable.Range(0, PhaseCount)
                        .Select(phase => (Phase: (Phase)(phase + 1), Landing: landings[((k - 1) * PhaseCount) + phase]))
                        .Where(landing => IsHit(landing.Landing))
                        .Select(static landing => (landing.Phase, landing.Landing!)),
                ];
                if (hits is []) continue;

                count++;
                if (shortest.Count < limit)
                    shortest.Add(new Hit(origin, swept.Header.Target, k, [.. hits.Select(hit => (hit.Phase, hit.Landing.Sphere, (IReadOnlyList<string>)[.. hit.Landing.Rulings.Select(ruling => swept.Rulings[ruling])]))]));
            }

        return (count, shortest);
    }

    private (FoundChain Chain, bool Differs) Simulate(ChainSimulator worker, Hit hit, Func<StoredRuling, Ruling, bool> selects)
    {
        Chain shape = LandingSearch.Shape(hit.Origin, hit.Target, hit.K);
        Chain chain = new(null, shape.Origin, shape.Fillers, shape.Target, new PhaseSet([.. hit.Landings.Select(static landing => landing.Phase)]));

        FoundLanding[] landings =
        [
            .. worker.SimulatePhases(chain, static scene => scene)
                .Where(static phase => phase.Result is { IsComplete: true, Loads: [.., { Landing: not null }] })
                .Select(phase =>
                {
                    LandingClassification classification = classifier.Classify(phase.Result.Loads[^1].Landing!, hit.Target.Scene);
                    return new FoundLanding(phase.TargetPhase, classification, [.. Matches(classification, selects)]);
                }),
        ];

        bool same = hit.Landings.Select(static landing => landing.Sphere).SequenceEqual(landings.Select(static landing => landing.Classification.Landing.Sphere.Address))
            && hit.Landings.Zip(landings).All(static pair =>
                pair.First.Rulings.SequenceEqual(StoredRuling.Of(pair.Second.Classification).Select(static ruling => ruling.ToJson())));
        return (new FoundChain(chain, landings), !same);
    }

    private static IEnumerable<LandingMatch> Matches(LandingClassification classification, Func<StoredRuling, Ruling, bool> selects)
    {
        IEnumerable<FieldClassification?> fields = classification.Fields.SelectMany(static field => field.Affected.Prepend(field)).Prepend(null);

        return fields.Zip(StoredRuling.Of(classification))
            .Select(ruling => (Field: ruling.First, Stored: ruling.Second, Ruling: (Ruling?)ruling.First ?? classification.Render))
            .Where(ruling => selects(ruling.Stored, ruling.Ruling))
            .Select(static ruling => new LandingMatch(Name(ruling.Stored), ruling.Field));
    }

    private static string Name(StoredRuling ruling) => ruling switch
    {
        { Rule: { } rule, Outcome: { } outcome } => $"{rule}/{outcome}",
        { Verdict: { } verdict } => verdict.OutcomeName(),
        _ => ruling.Rule!,
    };

    /// <remarks>
    /// An outcome the catalog no longer has, in a stale file, does nothing that is known.
    /// </remarks>
    private Ruling Resolve(StoredRuling stored) => stored is { Rule: { } rule, Outcome: { } outcome }
        ? outcomes.GetValueOrDefault((rule, outcome)) ?? new SweptRuling()
        : new SweptRuling { Verdict = stored.Verdict, Unknown = stored.Unknown };

    private sealed record Hit(LoadKey Origin, LoadKey Target, int K, IReadOnlyList<(Phase Phase, uint Sphere, IReadOnlyList<string> Rulings)> Landings);

    private sealed record SweptRuling : Ruling;
}

/// <summary>
/// What a <see cref="SweepSearch"/> found.
/// </summary>
/// <param name="Total">How many chains match, each an origin, a target and a length, on any phase.</param>
/// <param name="Shortest">The shortest of them, simulated.</param>
/// <param name="Differing">Those of <paramref name="Shortest"/> that no longer land as the sweep stored: none unless what is stored is stale.</param>
public sealed record SweepFindings(int Total, IReadOnlyList<FoundChain> Shortest, IReadOnlyList<Chain> Differing);

/// <summary>
/// Something not known about the landings of a stored sweep.
/// </summary>
/// <param name="Unknown">What isn't known.</param>
/// <param name="Landings">How many landings have it, each counted once.</param>
/// <param name="FirstScene">The first scene, in the order of their tags, with a landing that has it.</param>
/// <param name="Shortest">The shortest chain to one.</param>
public sealed record SweptUnknown(UnknownResult Unknown, long Landings, string FirstScene, Chain Shortest);
