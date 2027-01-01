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
                .SelectMany(job => Rate(simulators.Value!, Filled(chain, job.Scene, job.Phase), job.Scene, sceneOf, positions)),
        ];

        ILookup<(Phase, int), RatedFiller> byPlace = rated.ToLookup(static filler => (filler.TargetPhase, filler.Position));
        return [.. phases.Phases.Select(phase => new FillerPhase(phase, [.. positions.Select(position => new FillerPosition(position, [.. byPlace[(phase, position)]]))]))];
    }

    private static Chain Filled(Chain chain, string scene, Phase phase) => new(
        chain.Burns,
        chain.Origin,
        chain.Fillers.Select(filler => filler.Level is null ? new FillerStep(scene, filler.Count) : filler),
        chain.Target,
        chain.IsFull ? null : new PhaseSet(phase));

    private RatedFiller[] Rate(ChainSimulator worker, Chain filled, string scene, Func<string, string> sceneOf, int[] positions) =>
    [
        .. worker.Simulate(filled, sceneOf).SelectMany(phase => phase.Result.Loads
            .Where(load => load.Landing is not null && positions.Contains(load.Position))
            .Select(load => RatedFiller.Of(phase.TargetPhase, load.Position, scene, classifier.Classify(load.Landing!, scene)))),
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
/// <param name="Landing">What the level's landing does.</param>
/// <param name="Reasons">The rulings that give the rating; none when it is <see cref="LandingRating.Clean"/>.</param>
public sealed record RatedFiller(Phase TargetPhase, int Position, string Scene, LandingRating Rating, bool ShiftsSave, LandingResult Landing, IReadOnlyList<Ruling> Reasons)
{
    internal static RatedFiller Of(Phase phase, int position, string scene, LandingClassification classification)
    {
        LandingRating rating = classification.Rating;
        return new(
            phase,
            position,
            scene,
            rating,
            classification.ShiftsSave,
            LandingResult.Of(classification),
            rating is LandingRating.Clean ? [] : [.. classification.Rulings.Where(ruling => ruling.Rating == rating)]);
    }
}
