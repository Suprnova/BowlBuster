using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Simulation;

namespace BowlBuster.Search;

/// <summary>
/// Rates which recorded levels can stand in for a chain's unnamed fillers, at each position.
/// </summary>
/// <remarks>
/// A filler moves the loads after it by its leak alone, so each level is simulated in every unnamed position at once and
/// its rating at one holds whatever fills the others. The exception is a landing above the level's heap: it is rated on
/// what the same level left there, and a different level before it can leave something else.
/// </remarks>
/// <param name="profile">The platform's constants.</param>
/// <param name="library">The recordings, which give the levels.</param>
/// <param name="simulator">Makes a simulator over <paramref name="library"/>. Each thread searches with its own, since a simulator isn't thread-safe; what they read from, such as the disc's layers, can be shared if it is.</param>
/// <param name="classifier">Classifies the landings.</param>
public sealed class FillerSearch(PlatformProfile profile, RecordingLibrary library, Func<ChainSimulator> simulator, Classifier classifier)
{
    /// <summary>
    /// The scenes that can be fillers: those recorded in no costume, since a chain can't write a filler's, that don't set
    /// the sphere.
    /// </summary>
    public IReadOnlyList<string> Candidates => field ??= [.. library.Keys.Where(key => key.Costumes.IsEmpty && library.HasLanding(key, profile)).Select(static key => key.Scene)];

    /// <summary>
    /// Rates every candidate at every unnamed position of a chain.
    /// </summary>
    /// <param name="chain">The chain. Its named fillers stay as they are.</param>
    /// <param name="sceneOf">Maps a level as the chain writes it to its scene.</param>
    /// <returns>The ratings on each phase the chain's target may be on. A position the simulation never reached has none.</returns>
    /// <exception cref="ArgumentException"><paramref name="chain"/> has no unnamed filler.</exception>
    public IReadOnlyList<FillerPhase> Rate(Chain chain, Func<string, string> sceneOf)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(sceneOf);

        int[] positions = [.. chain.Fillers.SelectMany(static filler => Enumerable.Repeat(filler.Level is null, filler.Count)).Index().Where(static load => load.Item).Select(static load => load.Index + 1)];
        if (positions is []) throw new ArgumentException("The chain has no unnamed filler.", nameof(chain));

        PhaseSet phases = chain.Timing is { } timing ? new(timing.Target.Phase) : chain.TargetPhases ?? PhaseSet.All;
        using ThreadLocal<ChainSimulator> simulators = new(simulator);
        RatedFiller[] rated =
        [
            .. phases.Phases
                .SelectMany(phase => Candidates.Select(scene => (Phase: phase, Scene: scene)))
                .AsParallel()
                .AsOrdered()
                .SelectMany(job => Rate(simulators.Value!, Filled(chain, job.Scene, job.Phase), sceneOf, positions)),
        ];

        ILookup<(Phase, int), RatedFiller> byPlace = rated.ToLookup(static filler => (filler.TargetPhase, filler.Position));
        return [.. phases.Phases.Select(phase => new FillerPhase(phase, [.. positions.Select(position => new FillerPosition(position, [.. byPlace[(phase, position)]]))]))];
    }

    /// <summary>
    /// Chooses a level for every unnamed position, switching levels as rarely as it can, and rates the finished chain by
    /// simulating it.
    /// </summary>
    /// <param name="chain">The chain.</param>
    /// <param name="sceneOf">Maps a level as the chain writes it to its scene.</param>
    /// <param name="rated">What <see cref="Rate(Chain, Func{string, string})"/> gave for the chain.</param>
    /// <param name="preferred">The scenes to use wherever they are as good as any other, best first.</param>
    /// <returns>A plan per phase, in the order of <paramref name="rated"/>.</returns>
    /// <remarks>
    /// A clean level comes before an unknown one, then the preferred ones in their order, then the level already in use,
    /// then the one that stays as good for the longest, then one that doesn't shift its saved state. An unsafe level is
    /// never chosen, and neither is one whose saved state an earlier choice may have shifted.
    /// </remarks>
    public IReadOnlyList<FillerPlan> Plan(Chain chain, Func<string, string> sceneOf, IReadOnlyList<FillerPhase> rated, IReadOnlyList<string> preferred)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(sceneOf);
        ArgumentNullException.ThrowIfNull(rated);
        ArgumentNullException.ThrowIfNull(preferred);

        ChainSimulator worker = simulator();
        return [.. rated.Select(phase => Plan(worker, chain, sceneOf, phase, preferred))];
    }

    /// <summary>
    /// Plans the fillers of each chain a <see cref="LandingSearch"/> found, on each phase it was found on.
    /// </summary>
    /// <param name="found">The chains.</param>
    /// <param name="preferred">The scenes to use wherever they are as good as any other, best first.</param>
    /// <returns>Each chain's plans, in the order of <paramref name="found"/>. A chain with no fillers has none.</returns>
    /// <remarks>
    /// A level's rating depends on the load the origin is on and the position, not on the target, so the chains from one
    /// origin share the ratings of the longest.
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<FillerPlan>> Plan(IReadOnlyList<FoundChain> found, IReadOnlyList<string> preferred)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(preferred);

        Dictionary<(LevelStep, Phase), IReadOnlyList<FillerPosition>> ratings = found
            .Where(static chain => chain.Chain.K > 1)
            .SelectMany(static chain => chain.Landings.Select(landing => (chain.Chain, landing.Phase)))
            .GroupBy(static place => (place.Chain.Origin, OriginPhase(place.Chain, place.Phase)))
            .ToDictionary(static group => group.Key, group =>
            {
                (Chain longest, Phase phase) = group.MaxBy(static place => place.Chain.K);
                return Rate(OnPhase(longest, longest.Fillers, phase), static scene => scene).Single().Positions;
            });

        using ThreadLocal<ChainSimulator> simulators = new(simulator);
        return
        [
            .. found
                .AsParallel()
                .AsOrdered()
                .Select(chain => chain.Chain.K is 1
                    ? (IReadOnlyList<FillerPlan>)[]
                    : [.. chain.Landings.Select(landing => Plan(
                        simulators.Value!,
                        chain.Chain,
                        static scene => scene,
                        new FillerPhase(landing.Phase, [.. ratings[(chain.Chain.Origin, OriginPhase(chain.Chain, landing.Phase))].Take(chain.Chain.K - 1)]),
                        preferred))]),
        ];
    }

    private static Phase OriginPhase(Chain chain, Phase target) => OnPhase(chain, chain.Fillers, target).OriginPhases.Phases.Single();

    private FillerPlan Plan(ChainSimulator worker, Chain chain, Func<string, string> sceneOf, FillerPhase rated, IReadOnlyList<string> preferred)
    {
        IReadOnlyList<SimulatedLoad> unfilled = chain.Fillers.Any(static filler => filler.Level is not null)
            ? LoadsOf(worker.Simulate(OnPhase(chain, chain.Fillers, rated.TargetPhase), sceneOf))
            : [];
        FillerChoice choice = FillerPlanner.Choose(
            [.. chain.Fillers.SelectMany(filler => Enumerable.Repeat(filler.Level is { } level ? sceneOf(level) : null, filler.Count))],
            sceneOf(chain.Target.Level),
            unfilled,
            rated.Positions,
            preferred);
        if (choice.StoppedAt is { } position) return new FillerPlan(rated.TargetPhase, null, [], position);

        Chain planned = OnPhase(chain, Runs(choice.Scenes), rated.TargetPhase);
        return new FillerPlan(
            rated.TargetPhase,
            planned,
            [
                .. LoadsOf(worker.Simulate(planned, sceneOf))
                    .Where(load => load.Landing is not null && load.Position < chain.K)
                    .Select(load => PlannedFiller.Of(load, classifier)),
            ],
            null);
    }

    private static IReadOnlyList<SimulatedLoad> LoadsOf(IReadOnlyList<PhaseResult> phases) => phases.Single().Result.Loads;

    private static IEnumerable<FillerStep> Runs(IReadOnlyList<string> scenes)
    {
        for (int start = 0; start < scenes.Count;)
        {
            int count = scenes.Skip(start).TakeWhile(scene => scene == scenes[start]).Count();
            yield return new FillerStep(scenes[start], count);
            start += count;
        }
    }

    private static Chain Filled(Chain chain, string scene, Phase phase) =>
        OnPhase(chain, chain.Fillers.Select(filler => filler.Level is null ? new FillerStep(scene, filler.Count) : filler), phase);

    private static Chain OnPhase(Chain chain, IEnumerable<FillerStep> fillers, Phase phase) =>
        new(chain.Burns, chain.Origin, fillers, chain.Target, chain.IsFull ? null : new PhaseSet(phase));

    private RatedFiller[] Rate(ChainSimulator worker, Chain filled, Func<string, string> sceneOf, int[] positions) =>
    [
        .. worker.Simulate(filled, sceneOf).SelectMany(phase => phase.Result.Loads
            .Where(load => load.Landing is not null && positions.Contains(load.Position))
            .Select(load => RatedFiller.Of(phase.TargetPhase, load, classifier))),
    ];
}

/// <summary>
/// A chain's fillers, rated with its target on one phase.
/// </summary>
/// <param name="TargetPhase">The target's phase.</param>
/// <param name="Positions">The unnamed positions, in order.</param>
public sealed record FillerPhase(Phase TargetPhase, IReadOnlyList<FillerPosition> Positions);

/// <summary>
/// A position in a chain and how each level does there.
/// </summary>
/// <param name="Position">The load's index in the chain.</param>
/// <param name="Levels">Each candidate, by scene.</param>
public sealed record FillerPosition(int Position, IReadOnlyList<RatedFiller> Levels);

/// <summary>
/// A level rated at a position.
/// </summary>
/// <param name="TargetPhase">The target's phase.</param>
/// <param name="Position">The load's index in the chain.</param>
/// <param name="Scene">The level's scene.</param>
/// <param name="Rating">Whether the level can fill the position.</param>
/// <param name="ShiftsSave">Whether the level's saved state is read out of step if the load resets.</param>
/// <param name="IsAboveHeap">Whether the stale write falls above the level's heap, so the render reads what an earlier load left there.</param>
/// <param name="CoversStaleSphere">Whether the level leaves its own bytes there for later loads.</param>
/// <param name="Landing">What the level's landing does.</param>
/// <param name="Reasons">The rulings that give the rating; none when it is <see cref="LandingRating.Clean"/>.</param>
public sealed record RatedFiller(
    Phase TargetPhase,
    int Position,
    string Scene,
    LandingRating Rating,
    bool ShiftsSave,
    bool IsAboveHeap,
    bool CoversStaleSphere,
    LandingResult Landing,
    IReadOnlyList<Ruling> Reasons)
{
    internal static RatedFiller Of(Phase phase, SimulatedLoad load, Classifier classifier)
    {
        string scene = load.Source!.Load.Key.Scene;
        LandingClassification classification = classifier.Classify(load.Landing!, scene);
        LandingRating rating = classification.Rating;
        return new(
            phase,
            load.Position,
            scene,
            rating,
            classification.ShiftsSave,
            load.Landing!.Sphere.Address >= load.Landing.Heap.Top,
            load.CoversStaleSphere,
            LandingResult.Of(classification),
            rating is LandingRating.Clean ? [] : [.. classification.Rulings.Where(ruling => ruling.Rating == rating)]);
    }
}

/// <summary>
/// Levels chosen for a chain's unnamed positions, with its target on one phase.
/// </summary>
/// <param name="TargetPhase">The target's phase.</param>
/// <param name="Chain">The chain with every filler named, by scene where it was chosen, or <see langword="null"/> when a position can't be filled.</param>
/// <param name="Fillers">Every filler of the finished chain that has a landing, those it already named included, rated by simulating it.</param>
/// <param name="StoppedAt">The first position no level can fill, or <see langword="null"/>.</param>
public sealed record FillerPlan(Phase TargetPhase, Chain? Chain, IReadOnlyList<PlannedFiller> Fillers, int? StoppedAt)
{
    /// <summary>
    /// How many times the fillers change from one level to another.
    /// </summary>
    public int Switches => Chain is null ? 0 : Chain.Fillers.Count - 1;
}

/// <summary>
/// A filler of a finished chain.
/// </summary>
/// <param name="Position">The load's index in the chain.</param>
/// <param name="Scene">The level's scene.</param>
/// <param name="Rating">Whether the level can fill the position, after the levels before it.</param>
/// <param name="ShiftsSave">Whether the level's saved state is read out of step if the load resets.</param>
public sealed record PlannedFiller(int Position, string Scene, LandingRating Rating, bool ShiftsSave)
{
    internal static PlannedFiller Of(SimulatedLoad load, Classifier classifier)
    {
        string scene = load.Source!.Load.Key.Scene;
        LandingClassification classification = classifier.Classify(load.Landing!, scene);
        return new(load.Position, scene, classification.Rating, classification.ShiftsSave);
    }
}
