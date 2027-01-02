using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Recordings;
using BowlBuster.Search;

namespace BowlBuster.Sweeps;

/// <summary>
/// Reads a stored sweep by itself, without the recordings or the disc it was made from: which chains' landings match a
/// query, and what isn't known about its landings.
/// </summary>
/// <param name="folder">The folder the sweep is stored in.</param>
/// <param name="catalog">The catalog, which says what each stored outcome does.</param>
public sealed class StoredSweep(string folder, RuleCatalog catalog)
{
    private const int FilesAtOnce = 4;
    private const int PhaseCount = 4;

    private readonly Dictionary<(string Rule, string Outcome), Ruling> outcomes = catalog.Outcomes.ToDictionary(
        static outcome => (outcome.Rule.Id, outcome.Outcome.Id),
        static outcome => new SweptRuling().Applying(outcome.Rule, outcome.Outcome));

    /// <summary>
    /// The catalog the sweep is read with.
    /// </summary>
    public RuleCatalog Catalog => catalog;

    /// <summary>
    /// The sweep's files, by name. Whether the recordings or the disc changed since can't be told without them.
    /// </summary>
    public IReadOnlyList<StoredFile> Files => field ??= [.. SweepFile.AllIn(folder).Select(ReadFile)];

    /// <summary>
    /// Searches the targets that are stored, whether or not what is stored still holds.
    /// </summary>
    /// <param name="query">What to find, with no <see cref="SweepQuery.Problems"/>.</param>
    /// <param name="origins">The origins a chain may start from.</param>
    /// <param name="targets">The targets, each with a file. Chains of one length are given in the order of their targets' files.</param>
    /// <param name="maxLoads">The most loads from an origin to a target, or <see langword="null"/> for as many as each was swept to.</param>
    /// <param name="limit">How many of the shortest chains to give.</param>
    /// <returns>The chains, as they are stored.</returns>
    public StoredFindings Find(SweepQuery query, IReadOnlyCollection<LoadKey> origins, IReadOnlyCollection<LoadKey> targets, int? maxLoads, int limit)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        Func<StoredRuling, Ruling, bool> selects = query.Selector(catalog);
        HashSet<LoadKey> wanted = [.. origins];
        StoredFindings[] found =
        [
            .. targets
                .Select(target => SweepFile.PathOf(folder, target))
                .Order(StringComparer.Ordinal)
                .AsParallel()
                .AsOrdered()
                .WithDegreeOfParallelism(FilesAtOnce)
                .Select(path => Hits(SweepFile.Read(path), query, selects, wanted, maxLoads ?? int.MaxValue, limit)),
        ];

        return new StoredFindings(
            found.Sum(static target => target.Total),
            [.. found.SelectMany(static target => target.Shortest).OrderBy(static chain => chain.Chain.K).Take(limit)]);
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
                .OrderBy(target => SweepFile.PathOf(folder, target), StringComparer.Ordinal)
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
                return new SweptUnknown(unknown.Item, landings[unknown.Index], swept.Header.Target.Scene, LandingSearch.Shape(origin, swept.Header.Target, k, new PhaseSet(phase)));
            }),
        ];

        int Number(UnknownResult unknown)
        {
            if (numbers.TryGetValue(unknown, out int number)) return number;

            unknowns.Add(unknown);
            return numbers[unknown] = unknowns.Count - 1;
        }
    }

    private StoredFindings Hits(
        SweptTarget swept, SweepQuery query, Func<StoredRuling, Ruling, bool> selects, HashSet<LoadKey> origins, int maxLoads, int limit)
    {
        (StoredRuling Stored, Ruling Ruling)[] rulings = [.. swept.Rulings.Select(StoredRuling.FromJson).Select(stored => (stored, Resolve(stored)))];
        bool[] selected = [.. rulings.Select(ruling => selects(ruling.Stored, ruling.Ruling))];
        bool[] ruledOut = [.. rulings.Select(ruling => query.RulesOut(ruling.Ruling))];

        bool IsHit(StoredLanding? landing) => landing is not null && landing.Rulings.Any(ruling => selected[ruling]) && !landing.Rulings.Any(ruling => ruledOut[ruling]);

        (LoadKey Key, int MaxLoads, IReadOnlyList<StoredLanding?> Landings)[] wanted =
        [
            .. swept.Header.Origins.Zip(swept.Landings)
                .Where(origin => origins.Contains(origin.First.Origin))
                .Select(origin => (origin.First.Origin, Math.Min(origin.First.MaxLoads, maxLoads), origin.Second)),
        ];

        int count = 0;
        List<StoredChain> shortest = [];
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
                if (shortest.Count < limit) shortest.Add(new StoredChain(LandingSearch.Shape(origin, swept.Header.Target, k, new PhaseSet([.. hits.Select(static hit => hit.Phase)])), [.. hits.Select(hit => Landing(hit.Phase, hit.Landing))]));
            }

        return new StoredFindings(count, shortest);

        StoredChainLanding Landing(Phase phase, StoredLanding landing) => new(
            phase,
            landing.Sphere,
            [.. landing.Rulings.Select(ruling => rulings[ruling].Stored)],
            [.. landing.Rulings.Select(ruling => rulings[ruling].Ruling)],
            [.. landing.Rulings.Where(ruling => selected[ruling]).Select(ruling => new StoredMatch(rulings[ruling].Stored.Name, rulings[ruling].Stored.Place?.Where))]);
    }

    private StoredFile ReadFile(string path)
    {
        try
        {
            SweepHeader header = SweepFile.ReadHeader(path);
            return new StoredFile(path, header, [.. header.Basis.ChangesIn(catalog.MatchHash, SweepInputs.Build)]);
        }
        catch (InvalidDataException)
        {
            return new StoredFile(path, null, [SweepChange.Format]);
        }
    }

    /// <remarks>
    /// An outcome the catalog no longer has, in a stale file, does nothing that is known.
    /// </remarks>
    private Ruling Resolve(StoredRuling stored) => stored is { Rule: { } rule, Outcome: { } outcome }
        ? outcomes.GetValueOrDefault((rule, outcome)) ?? new SweptRuling()
        : new SweptRuling { Verdict = stored.Verdict, Unknown = stored.Unknown };

    private sealed record SweptRuling : Ruling;
}

/// <summary>
/// A file of a stored sweep.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Header">What it holds, or <see langword="null"/> when it can't be read.</param>
/// <param name="Changes">What changed since it was stored, of what can be told from the file: the format, the rules and the code.</param>
public sealed record StoredFile(string Path, SweepHeader? Header, IReadOnlyList<SweepChange> Changes);

/// <summary>
/// The chains of a stored sweep that match a query.
/// </summary>
/// <param name="Total">How many chains match, each an origin, a target and a length, on any phase.</param>
/// <param name="Shortest">The shortest of them.</param>
public sealed record StoredFindings(int Total, IReadOnlyList<StoredChain> Shortest);

/// <summary>
/// A chain of a stored sweep.
/// </summary>
/// <param name="Chain">The chain, whose <see cref="Chain.TargetPhases"/> are those it matches on. Its levels are scenes.</param>
/// <param name="Landings">The target's landing on each of those phases.</param>
public sealed record StoredChain(Chain Chain, IReadOnlyList<StoredChainLanding> Landings);

/// <summary>
/// A landing of a <see cref="StoredChain"/>.
/// </summary>
/// <param name="Phase">The target's phase.</param>
/// <param name="Sphere">The stale pointer's simulated address.</param>
/// <param name="Stored">Everything the landing does, as it is stored.</param>
/// <param name="Rulings">What the catalog makes of each of <paramref name="Stored"/>.</param>
/// <param name="Matches">What of it matches the query.</param>
public sealed record StoredChainLanding(
    Phase Phase, uint Sphere, IReadOnlyList<StoredRuling> Stored, IReadOnlyList<Ruling> Rulings, IReadOnlyList<StoredMatch> Matches);

/// <summary>
/// What of a stored landing matches.
/// </summary>
/// <param name="Name">The name of what it matches, as <see cref="LandingMatch.Name"/> gives it.</param>
/// <param name="Place">Where the field that matches is, as <see cref="LandingView.Place"/> prints it, or <see langword="null"/> for the render path.</param>
public sealed record StoredMatch(string Name, string? Place);

/// <summary>
/// Something not known about the landings of a stored sweep.
/// </summary>
/// <param name="Unknown">What isn't known.</param>
/// <param name="Landings">How many landings have it, each counted once.</param>
/// <param name="FirstScene">The first scene, in the order of their tags, with a landing that has it.</param>
/// <param name="Shortest">The shortest chain to one.</param>
public sealed record SweptUnknown(UnknownResult Unknown, long Landings, string FirstScene, Chain Shortest);
