using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Simulation;

namespace BowlBuster.Search;

/// <summary>
/// Finds the chains whose target landing matches a hypothesis, by simulating every recorded origin into every recorded
/// target at every length and on every phase.
/// </summary>
/// <remarks>
/// The loads between the origin and the target are simulated as unnamed fillers, so a chain found says nothing of what
/// its fillers' own landings do.
/// </remarks>
/// <param name="profile">The platform's constants.</param>
/// <param name="library">The recordings, which give the origins and the targets.</param>
/// <param name="simulator">Makes a simulator over <paramref name="library"/>. Each thread searches with its own, since a simulator isn't thread-safe; what they read from, such as the disc's layers, can be shared if it is.</param>
/// <param name="classifier">Classifies the landings and matches them with its catalog's hypotheses.</param>
public sealed class LandingSearch(PlatformProfile profile, RecordingLibrary library, Func<ChainSimulator> simulator, Classifier classifier)
{
    /// <summary>
    /// The loads a chain can start from: those that set the sphere.
    /// </summary>
    public IReadOnlyList<LoadKey> Origins => field ??= [.. library.Keys.Where(key => library.SetsSphere(key, profile))];

    /// <summary>
    /// Finds the loads that hypotheses can be tested in: those with a landing, in a scene one of the hypotheses is about.
    /// </summary>
    /// <param name="hypotheses">The hypotheses.</param>
    /// <returns>The loads.</returns>
    public IReadOnlyList<LoadKey> Targets(IReadOnlyCollection<Hypothesis> hypotheses)
    {
        ArgumentNullException.ThrowIfNull(hypotheses);
        return
        [
            .. library.Keys.Where(key => library.HasLanding(key, profile)
                && hypotheses.Any(hypothesis => !hypothesis.When.TryGetValue(CatalogNames.Scene, out IReadOnlyList<string>? scenes) || scenes.Contains(key.Scene))),
        ];
    }

    /// <summary>
    /// Searches every chain up to a length.
    /// </summary>
    /// <param name="hypotheses">The hypotheses, from the classifier's catalog. A chain that matches any of them is found.</param>
    /// <param name="maxLoads">The most loads from the origin to the target: the greatest <see cref="Chain.K"/>.</param>
    /// <returns>The chains found, shortest first.</returns>
    public IReadOnlyList<FoundChain> Find(IReadOnlyCollection<Hypothesis> hypotheses, int maxLoads)
    {
        ArgumentNullException.ThrowIfNull(hypotheses);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLoads, 1);

        IReadOnlyList<LoadKey> targets = Targets(hypotheses);
        using ThreadLocal<ChainSimulator> simulators = new(simulator);
        return
        [
            .. Origins
                .SelectMany(origin => targets.SelectMany(target => Enumerable.Range(1, maxLoads).Select(k => (Origin: origin, Target: target, K: k))))
                .AsParallel()
                .AsOrdered()
                .Select(chain => Find(simulators.Value!, chain.Origin, chain.Target, chain.K, hypotheses))
                .OfType<FoundChain>()
                .AsEnumerable()
                .OrderBy(static found => found.Chain.K),
        ];
    }

    /// <summary>
    /// The chain from an origin to a target <paramref name="k"/> loads later, with unnamed fillers between them, on every phase unless
    /// <paramref name="phases"/> says which.
    /// </summary>
    internal static Chain Shape(LoadKey origin, LoadKey target, int k, PhaseSet? phases = null) =>
        new(null, new LevelStep(origin.Scene, origin.Costumes), k is 1 ? [] : [new FillerStep(null, k - 1)], new LevelStep(target.Scene, target.Costumes), phases);

    private FoundChain? Find(ChainSimulator worker, LoadKey origin, LoadKey target, int k, IReadOnlyCollection<Hypothesis> wanted)
    {
        Chain shape = Shape(origin, target, k);

        FoundLanding[] landings =
        [
            .. worker.SimulatePhases(shape, static scene => scene)
                .Where(static phase => phase.Result is { IsComplete: true, Loads: [.., { Landing: not null }] })
                .Select(phase => Match(phase.TargetPhase, classifier.Classify(phase.Result.Loads[^1].Landing!, target.Scene), wanted))
                .Where(static landing => landing.Matches.Count > 0),
        ];

        return landings is []
            ? null
            : new FoundChain(new Chain(null, shape.Origin, shape.Fillers, shape.Target, new PhaseSet([.. landings.Select(static landing => landing.Phase)])), landings);
    }

    private static FoundLanding Match(Phase phase, LandingClassification classification, IReadOnlyCollection<Hypothesis> wanted)
    {
        return new(
            phase,
            classification,
            [
                .. Wanted(classification.Render).Select(static hypothesis => new LandingMatch(hypothesis.Id, null)),
                .. classification.Fields
                    .SelectMany(static field => field.Affected.Prepend(field))
                    .SelectMany(field => Wanted(field).Select(hypothesis => new LandingMatch(hypothesis.Id, field))),
            ]);

        IEnumerable<Hypothesis> Wanted(Ruling ruling) => ruling.Hypotheses.Where(hypothesis => wanted.Contains(hypothesis));
    }
}

/// <summary>
/// A chain a search found.
/// </summary>
/// <param name="Chain">The chain, whose <see cref="Chain.TargetPhases"/> are those it was found on. Its levels are scenes.</param>
/// <param name="Landings">The target's landing on each of those phases.</param>
public sealed record FoundChain(Chain Chain, IReadOnlyList<FoundLanding> Landings);

/// <summary>
/// A landing that matches what was searched for.
/// </summary>
/// <param name="Phase">The target's phase.</param>
/// <param name="Classification">Everything the landing does.</param>
/// <param name="Matches">What it matches.</param>
public sealed record FoundLanding(Phase Phase, LandingClassification Classification, IReadOnlyList<LandingMatch> Matches);

/// <summary>
/// What of a landing matches.
/// </summary>
/// <param name="Name">What it matches or how it was classified: a hypothesis's ID; or a rule's ID with its outcome's after a slash, or the engine's verdict.</param>
/// <param name="Field">The field, or for a lookup entry the object that loses it; <see langword="null"/> for the render path.</param>
public readonly record struct LandingMatch(string Name, FieldClassification? Field);
