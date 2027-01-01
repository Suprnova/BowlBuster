using BowlBuster.Classification;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Search;
using BowlBuster.Simulation;
using System.Collections.Concurrent;

namespace BowlBuster.Sweeps;

/// <summary>
/// Simulates and classifies recorded origins into recorded targets at every length and on every phase, and stores the
/// landings in a file per target, doing only what isn't stored yet or is stale.
/// </summary>
/// <remarks>
/// The loads between an origin and its target are simulated as unnamed fillers, as in <see cref="LandingSearch"/>.
/// </remarks>
/// <param name="profile">The platform's constants.</param>
/// <param name="library">The recordings, which give the origins and the targets.</param>
/// <param name="simulator">Makes a simulator over <paramref name="library"/>. Each thread has its own.</param>
/// <param name="classifier">Classifies the landings.</param>
/// <param name="basis">What <paramref name="simulator"/> and <paramref name="classifier"/> compute from.</param>
/// <param name="folder">The folder the files are in, which exists.</param>
public sealed class Sweep(
    PlatformProfile profile, RecordingLibrary library, Func<ChainSimulator> simulator, Classifier classifier, SweepBasis basis, string folder)
{
    /// <summary>
    /// The loads a chain can start from: those that set the sphere.
    /// </summary>
    public IReadOnlyList<LoadKey> Origins => field ??= [.. library.Keys.Where(key => library.SetsSphere(key, profile))];

    /// <summary>
    /// The loads with a landing.
    /// </summary>
    public IReadOnlyList<LoadKey> Targets => field ??= [.. library.Keys.Where(key => library.HasLanding(key, profile))];

    /// <summary>
    /// Tells what is stored for a target, and how much of it still holds.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <returns>The target's status.</returns>
    public SweepStatus Status(LoadKey target)
    {
        string path = SweepFile.PathOf(folder, target);
        if (!File.Exists(path)) return new SweepStatus(target, null, [], []);

        SweepHeader header;
        try
        {
            header = SweepFile.ReadHeader(path);
        }
        catch (InvalidDataException)
        {
            return new SweepStatus(target, null, [SweepChange.Format], []);
        }

        SweepChange[] changes =
        [
            .. header.Basis.Rules == basis.Rules ? Array.Empty<SweepChange>() : [SweepChange.Rules],
            .. header.Basis.Code == basis.Code ? Array.Empty<SweepChange>() : [SweepChange.Code],
            .. header.Basis.Disc == basis.Disc ? Array.Empty<SweepChange>() : [SweepChange.Disc],
            .. header.TargetLoads == SweepInputs.Loads(library, target) ? Array.Empty<SweepChange>() : [SweepChange.Recordings],
        ];
        return new SweepStatus(target, header, changes, changes is [] ? [.. header.Origins.Where(IsCurrent)] : []);
    }

    /// <summary>
    /// Sweeps origins into a target. What is stored for the target and still holds is kept, for these origins and any
    /// other; what no longer holds is dropped.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="origins">The origins wanted.</param>
    /// <param name="maxLoads">The most loads from an origin to the target.</param>
    /// <param name="threads">How many threads to use.</param>
    /// <returns>What was done.</returns>
    public SweepProgress Run(LoadKey target, IReadOnlyCollection<LoadKey> origins, int maxLoads, int threads)
    {
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLoads, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(threads, 1);

        HashSet<LoadKey> wanted = [.. origins];
        SweepStatus status = Status(target);
        SweptOrigin[] kept = [.. status.Current.Where(origin => !wanted.Contains(origin.Origin) || origin.MaxLoads >= maxLoads)];
        LoadKey[] missing = [.. wanted.Except(kept.Select(static origin => origin.Origin))];
        if (missing is []) return new SweepProgress(0, kept.Length);

        RulingTable table = new();
        Dictionary<LoadKey, (SweptOrigin Origin, IReadOnlyList<StoredLanding?> Landings)> swept = Kept(target, kept, table);
        using ThreadLocal<ChainSimulator> simulators = new(simulator);

        foreach ((SweptOrigin Origin, IReadOnlyList<StoredLanding?> Landings) origin in Partitioner.Create(missing, EnumerablePartitionerOptions.NoBuffering)
            .AsParallel()
            .WithDegreeOfParallelism(threads)
            .Select(origin => (new SweptOrigin(origin, maxLoads, SweepInputs.Loads(library, origin)), Simulate(simulators.Value!, origin, target, maxLoads, table))))
            swept.Add(origin.Origin.Origin, origin);

        SweepFile.Write(SweepFile.PathOf(folder, target), Assemble(target, [.. Origins.Where(swept.ContainsKey).Select(origin => swept[origin])], table));
        return new SweepProgress(missing.Length, kept.Length);
    }

    private bool IsCurrent(SweptOrigin origin) => Origins.Contains(origin.Origin) && origin.Loads == SweepInputs.Loads(library, origin.Origin);

    private Dictionary<LoadKey, (SweptOrigin Origin, IReadOnlyList<StoredLanding?> Landings)> Kept(LoadKey target, SweptOrigin[] kept, RulingTable table)
    {
        if (kept is []) return [];

        SweptTarget stored = SweepFile.Read(SweepFile.PathOf(folder, target));
        int[] numbers = [.. stored.Rulings.Select(table.Add)];
        return stored.Header.Origins.Zip(stored.Landings)
            .Where(origin => kept.Contains(origin.First))
            .ToDictionary(static origin => origin.First.Origin, origin => (origin.First, Renumber(origin.Second, ruling => numbers[ruling])));
    }

    private StoredLanding?[] Simulate(ChainSimulator worker, LoadKey origin, LoadKey target, int maxLoads, RulingTable table) =>
    [
        .. Enumerable.Range(1, maxLoads)
            .SelectMany(k => worker.SimulatePhases(LandingSearch.Shape(origin, target, k), static scene => scene))
            .Select(phase => phase.Result is { IsComplete: true, Loads: [.., { Landing: { } landing }] }
                ? new StoredLanding(landing.Sphere.Address, [.. StoredRuling.Of(classifier.Classify(landing, target.Scene)).Select(ruling => table.Add(ruling.ToJson()))])
                : null),
    ];

    /// <remarks>
    /// Threads number rulings in the order they meet them, so they are numbered again by first use, which makes the file
    /// the same whatever the threads did.
    /// </remarks>
    private SweptTarget Assemble(LoadKey target, IReadOnlyList<(SweptOrigin Origin, IReadOnlyList<StoredLanding?> Landings)> origins, RulingTable table)
    {
        Dictionary<int, int> numbers = [];
        List<string> rulings = [];

        int Number(int ruling)
        {
            if (numbers.TryGetValue(ruling, out int number)) return number;

            rulings.Add(table[ruling]);
            return numbers[ruling] = rulings.Count - 1;
        }

        IReadOnlyList<StoredLanding?>[] landings = [.. origins.Select(origin => Renumber(origin.Landings, Number))];
        SweepHeader header = new(SweepFile.FormatVersion, target, basis, SweepInputs.Loads(library, target), [.. origins.Select(static origin => origin.Origin)]);
        return new SweptTarget(header, rulings, landings);
    }

    private static IReadOnlyList<StoredLanding?> Renumber(IReadOnlyList<StoredLanding?> landings, Func<int, int> number) =>
        [.. landings.Select(landing => landing is null ? null : landing with { Rulings = [.. landing.Rulings.Select(number)] })];

    /// <summary>
    /// Every distinct ruling the threads have met, each with a number.
    /// </summary>
    private sealed class RulingTable
    {
        private readonly ConcurrentDictionary<string, int> numbers = new(StringComparer.Ordinal);
        private readonly List<string> rulings = [];
        private readonly Lock adding = new();

        public string this[int number] => rulings[number];

        public int Add(string ruling)
        {
            if (numbers.TryGetValue(ruling, out int known)) return known;

            using Lock.Scope scope = adding.EnterScope();
            if (numbers.TryGetValue(ruling, out known)) return known;

            rulings.Add(ruling);
            return numbers[ruling] = rulings.Count - 1;
        }
    }
}

/// <summary>
/// What a <see cref="Sweep"/> did for a target.
/// </summary>
/// <param name="Swept">How many origins it simulated.</param>
/// <param name="Kept">How many stored origins it kept.</param>
public readonly record struct SweepProgress(int Swept, int Kept);

/// <summary>
/// What is stored for a target.
/// </summary>
/// <param name="Target">The target.</param>
/// <param name="Stored">What its file holds, or <see langword="null"/> when there is no file or it can't be read.</param>
/// <param name="Changes">What changed since it was stored, which makes all of it stale.</param>
/// <param name="Current">The origins whose landings still hold: none when anything in <paramref name="Changes"/> did, and otherwise those whose own recordings are the same.</param>
public sealed record SweepStatus(LoadKey Target, SweepHeader? Stored, IReadOnlyList<SweepChange> Changes, IReadOnlyList<SweptOrigin> Current);

/// <summary>
/// What can make everything stored for a target stale.
/// </summary>
public enum SweepChange
{
    /// <summary>The file is damaged, or another version of BowlBuster wrote it in another format.</summary>
    Format,

    /// <summary>The catalog's rules can select other outcomes.</summary>
    Rules,

    /// <summary>BowlBuster's library or EvilHop is another build.</summary>
    Code,

    /// <summary>The disc's archives are others.</summary>
    Disc,

    /// <summary>The target has other recordings.</summary>
    Recordings,
}
