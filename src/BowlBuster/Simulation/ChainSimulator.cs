using BowlBuster.Chains;
using BowlBuster.Landings;
using BowlBuster.Loads;
using BowlBuster.Memory;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Replay;

namespace BowlBuster.Simulation;

/// <summary>
/// Simulates chains by replaying each load's recorded requests on one heap, from the first load's recorded start state.
/// </summary>
/// <remarks>
/// A load running later than its recording is reached by extra leaks, one per load, since a leak is all a load leaves
/// behind. Whether a load sets the sphere comes from its recording alone: the requests either hold the allocation or
/// they don't. A chain's named origin isn't checked against this, so a filler that sets the sphere simply takes over.
/// An unnamed filler is simulated as its leak alone, which places every later load where any filler would.
/// <para>
/// The state after the last origin simulated is kept for each load it started on, so simulating many chains from one
/// origin before moving to the next replays each origin once per load. A simulator isn't thread-safe.
/// </para>
/// </remarks>
/// <param name="profile">The platform's constants.</param>
/// <param name="library">The recordings to draw on.</param>
/// <param name="captures">Where to find captures for original bytes, or <see langword="null"/> for none.</param>
/// <param name="layers">The archive layers on disc, for bytes no capture holds and for naming what a word lands in, or <see langword="null"/> for none.</param>
public sealed class ChainSimulator(
    PlatformProfile profile,
    RecordingLibrary library,
    ICaptureSource? captures = null,
    ILayerSource? layers = null)
{
    private static readonly LoadContext UnnamedContext = new(null, []);

    private readonly OriginalBytesReader originals = new(profile, layers);
    private readonly RegionNamer namer = new(profile, layers);
    private readonly AllocRequest leakedEntity = new(profile.PlayerEntitySize, 0, 0, profile.Sites.PlayerEntity);
    private readonly Dictionary<LoadSource, LoadContext> contextOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LoadNumber, ReplayState> afterOrigin = [];

    private LoadKey? originKey;

    /// <summary>
    /// Simulates a chain.
    /// </summary>
    /// <param name="plan">The loads to simulate.</param>
    /// <returns>A result per load, or the recordings the plan lacks.</returns>
    /// <exception cref="ArgumentException"><paramref name="plan"/> has no loads, or its first names no level.</exception>
    /// <exception cref="InvalidOperationException">A recorded load started at another heap depth from the load before it. Every validated load starts at the leak's depth.</exception>
    public ChainResult Simulate(ChainPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Loads is [] or [null, ..]) throw new ArgumentException("A plan starts with a load that names its level.", nameof(plan));

        LoadSource?[] sources = [.. plan.Loads.Select((key, position) => key is { } load ? Select(load, LoadAt(plan, position), position) : null)];
        CaptureRequest[] missing =
        [
            .. plan.Loads
                .Select((key, position) => (Key: key, Position: position))
                .Where(load => load.Key is not null && sources[load.Position] is null)
                .Select(load => new CaptureRequest(load.Key!.Value, LoadAt(plan, load.Position))),
        ];

        return missing.Length > 0
            ? new ChainResult([], missing, null)
            : Replay(plan, sources);
    }

    /// <summary>
    /// Simulates a chain on each phase its target may be on: the one its loads fix when it starts at <c>[load]</c>, else
    /// those of <see cref="SimulatePhases"/>.
    /// </summary>
    /// <param name="chain">The chain.</param>
    /// <param name="sceneOf">Maps a level as the chain writes it to its scene.</param>
    /// <returns>A result per phase, in phase order.</returns>
    public IReadOnlyList<PhaseResult> Simulate(Chain chain, Func<string, string> sceneOf)
    {
        ArgumentNullException.ThrowIfNull(chain);
        return chain.Timing is { } timing
            ? [new PhaseResult(timing.Target.Phase, timing.Origin, Simulate(ChainPlan.From(chain, sceneOf)))]
            : SimulatePhases(chain, sceneOf);
    }

    /// <summary>
    /// Simulates a shape on each phase it allows, from the earliest origin load that puts its target there.
    /// </summary>
    /// <param name="shape">The shape, with the phases its target may be on, or all four when it names none.</param>
    /// <param name="sceneOf">Maps a level as the shape writes it to its scene.</param>
    /// <returns>A result per phase, in phase order.</returns>
    /// <exception cref="ArgumentException"><paramref name="shape"/> starts at <c>[load]</c>, which fixes its phase.</exception>
    public IReadOnlyList<PhaseResult> SimulatePhases(Chain shape, Func<string, string> sceneOf)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape.IsFull) throw new ArgumentException("A chain that starts at [load] has one phase.", nameof(shape));

        ChainPlan plan = ChainPlan.From(shape, sceneOf, new LoadNumber(1));
        LoadKey origin = plan.Loads[0]!.Value;
        IReadOnlyList<LoadSource> origins = library.Find(origin);

        return [.. (shape.TargetPhases ?? PhaseSet.All).Phases.Select(phase => origins.Count is 0
            ? new PhaseResult(phase, null, new ChainResult([], [new CaptureRequest(origin, null)], null))
            : Simulate(phase, plan with { FirstLoad = FirstOnPhase(origins[0].Number, shape.K, phase) }))];
    }

    private static LoadNumber LoadAt(ChainPlan plan, int position) => new(plan.FirstLoad.Value + position);

    private static LoadNumber FirstOnPhase(LoadNumber earliest, int k, Phase phase) => new(Enumerable
        .Range(earliest.Value, 4)
        .First(load => new LoadNumber(load + k).Phase == phase));

    private PhaseResult Simulate(Phase phase, ChainPlan plan) => new(phase, plan.FirstLoad, Simulate(plan));

    private LoadSource? Select(LoadKey key, LoadNumber load, int position)
    {
        IReadOnlyList<LoadSource> candidates = library.Find(key);

        return candidates.LastOrDefault(candidate => candidate.Number.Value <= load.Value)
            ?? (position > 0 && candidates.Count > 0 ? candidates[0] : null);
    }

    private ChainResult Replay(ChainPlan plan, LoadSource?[] sources)
    {
        LoadContext[] contexts = [.. sources.Select(ContextOf)];

        if (originKey != plan.Loads[0])
        {
            afterOrigin.Clear();
            originKey = plan.Loads[0];
        }

        if (!afterOrigin.TryGetValue(plan.FirstLoad, out ReplayState? origin))
        {
            origin = Start(sources[0]!, plan.FirstLoad);
            if (Replay(origin, sources[0], plan.FirstLoad, contexts) is { } exhausted) return new ChainResult([], [], exhausted);

            origin.Tracker.BeginLoad();
            afterOrigin[plan.FirstLoad] = origin;
        }

        ReplayState state = origin.Copy();

        for (int position = 1; position < sources.Length; position++)
        {
            if (position > 1) state.Tracker.BeginLoad();
            if (Replay(state, sources[position], LoadAt(plan, position), contexts) is { } exhausted) return new ChainResult(state.Loads, [], exhausted);
        }

        return new ChainResult(state.Loads, [], null);
    }

    private ReplayState Start(LoadSource first, LoadNumber firstLoad)
    {
        GameHeap heap = first.Load.Heap.Start.ToHeap(profile.Heap0);
        for (int leak = first.Number.Value; leak < firstLoad.Value; leak++)
        {
            heap.Allocate(profile.PlayerEntitySize, 0);
        }

        BlockTracker tracker = new(profile.Heap0);
        tracker.BeginLoad();
        return new ReplayState(heap, tracker, []);
    }

    private HeapExhaustion? Replay(ReplayState state, LoadSource? source, LoadNumber number, LoadContext[] contexts)
    {
        (GameHeap heap, BlockTracker tracker, List<SimulatedLoad> loads) = state;
        int position = loads.Count;
        HeapReplayer replayer = new(profile, heap);

        if (source is null)
        {
            if (tracker.Apply(replayer, 0, leakedEntity) is 0) return new HeapExhaustion(position, 0);

            loads.Add(new SimulatedLoad(position, number, null, LoadStatus.Unnamed, state.Sphere, null, tracker.HeapTop));
            return null;
        }

        HeapLog log = source.Load.Heap;
        int depth = heap.Depth;

        if (depth != log.Start.Depth)
            throw new InvalidOperationException($"A load that starts at depth {log.Start.Depth} can't follow one that ended at depth {depth}.");

        bool setsSphere = log.Requests.Any(IsSphere);
        Landing? landing = null;

        for (int op = 0; op <= log.Requests.Count; op++)
        {
            if (op == log.Cutoff?.RequestCount && !setsSphere && state.Sphere is { } stale)
                landing = Resolve(stale, tracker, heap, contexts);

            if (op == log.Requests.Count) break;

            uint? result = tracker.Apply(replayer, op, log.Requests[op]);

            if (result is 0) return new HeapExhaustion(position, op);
            if (result is { } instance && IsSphere(log.Requests[op])) state.Sphere = new SphereAssignment(position, instance);
        }

        tracker.PopTo(heap, depth);

        LoadStatus status = setsSphere ? LoadStatus.SetsSphere
            : state.Sphere is null ? LoadStatus.BeforeSphere
            : log.Cutoff is null ? LoadStatus.NoCutoff
            : LoadStatus.Landed;

        loads.Add(new SimulatedLoad(position, number, source, status, state.Sphere, landing, tracker.HeapTop));
        return null;
    }

    private LoadContext ContextOf(LoadSource? source)
    {
        if (source is null) return UnnamedContext;
        if (contextOf.TryGetValue(source, out LoadContext? known)) return known;

        return contextOf[source] = LoadContext.Of(source.Load.Heap, CaptureOf(source));
    }

    private ILoadCapture? CaptureOf(LoadSource source) =>
        source.Load.Heap.Cutoff?.CaptureId is { } id ? captures?.Find(source.RecordingId, id) : null;

    private Landing Resolve(SphereAssignment sphere, BlockTracker tracker, GameHeap heap, LoadContext[] contexts) => new(
        sphere,
        tracker.FindFrom(profile.Sites.PlayerEntity)?.Address,
        new LandingHeap(tracker.HeapTop, heap.Current.Cursor, heap.Depth),
        [.. profile.Footprint.Words.Select(word => Resolve(word, sphere, tracker, contexts))],
        FieldSplitter.Split(sphere.Address, profile.Footprint.Words, address => At(address, sphere, tracker, contexts)),
        new LandingMemory(originals, namer, [.. tracker.Live], contexts));

    private (LandingRegion Region, RegionName? Name) At(uint address, SphereAssignment sphere, BlockTracker tracker, LoadContext[] contexts)
    {
        LandingRegion region = tracker.Locate(address, sphere.Position);
        LoadContext? load = region.Block is { } block ? contexts[block.Position] : null;

        return (region, namer.Name(region, load, tracker.Live));
    }

    private LandingWord Resolve(FootprintWord word, SphereAssignment sphere, BlockTracker tracker, LoadContext[] contexts)
    {
        uint address = sphere.Address + word.Offset;
        LandingRegion region = tracker.Locate(address, sphere.Position);
        LoadContext? load = region.Block is { } block ? contexts[block.Position] : null;
        (OriginalBytes? original, bool isVolatile) = originals.Read(region, word, load?.Capture);

        return new LandingWord(word, address, region, original, isVolatile, namer.Name(region, load, tracker.Live));
    }

    private bool IsSphere(HeapRequest request) => request is PoolAllocRequest instance && instance.Caller == profile.Sites.Sphere;

    private sealed record ReplayState(GameHeap Heap, BlockTracker Tracker, List<SimulatedLoad> Loads)
    {
        public SphereAssignment? Sphere { get; set; }

        public ReplayState Copy() => new(Heap.Copy(), Tracker.Copy(), [.. Loads]) { Sphere = Sphere };
    }
}
