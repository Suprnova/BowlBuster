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
    private readonly OriginalBytesReader originals = new(profile, layers);
    private readonly RegionNamer namer = new(profile, layers);
    private readonly AllocRequest leakedEntity = new(profile.PlayerEntitySize, 0, 0, profile.Sites.PlayerEntity);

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
            : Replay(plan, sources[0]!, sources);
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

    private ChainResult Replay(ChainPlan plan, LoadSource first, LoadSource?[] sources)
    {
        GameHeap heap = first.Load.Heap.Start.ToHeap(profile.Heap0);
        for (int leak = first.Number.Value; leak < plan.FirstLoad.Value; leak++)
        {
            heap.Allocate(profile.PlayerEntitySize, 0);
        }

        LoadContext[] contexts = [.. sources.Select(source => source is null ? new LoadContext(null, []) : LoadContext.Of(source.Load.Heap, CaptureOf(source)))];
        BlockTracker tracker = new(profile.Heap0);
        List<SimulatedLoad> loads = [];
        SphereAssignment? sphere = null;

        for (int position = 0; position < sources.Length; position++)
        {
            if (sources[position] is not { } source)
            {
                tracker.BeginLoad();
                if (tracker.Apply(new HeapReplayer(profile, heap), 0, leakedEntity) is 0) return new ChainResult(loads, [], new HeapExhaustion(position, 0));

                loads.Add(new SimulatedLoad(position, LoadAt(plan, position), null, LoadStatus.Unnamed, sphere, null));
                continue;
            }

            HeapLog log = source.Load.Heap;
            int depth = heap.Depth;

            if (depth != log.Start.Depth)
                throw new InvalidOperationException($"A load that starts at depth {log.Start.Depth} can't follow one that ended at depth {depth}.");

            bool setsSphere = log.Requests.Any(IsSphere);
            HeapReplayer replayer = new(profile, heap);
            Landing? landing = null;
            tracker.BeginLoad();

            for (int op = 0; op <= log.Requests.Count; op++)
            {
                if (op == log.Cutoff?.RequestCount && !setsSphere && sphere is { } stale)
                    landing = Resolve(stale, tracker, heap, contexts);

                if (op == log.Requests.Count) break;

                uint? result = tracker.Apply(replayer, op, log.Requests[op]);

                if (result is 0) return new ChainResult(loads, [], new HeapExhaustion(position, op));
                if (result is { } instance && IsSphere(log.Requests[op])) sphere = new SphereAssignment(position, instance);
            }

            tracker.PopTo(heap, depth);

            LoadStatus status = setsSphere ? LoadStatus.SetsSphere
                : sphere is null ? LoadStatus.BeforeSphere
                : log.Cutoff is null ? LoadStatus.NoCutoff
                : LoadStatus.Landed;

            loads.Add(new SimulatedLoad(position, LoadAt(plan, position), source, status, sphere, landing));
        }

        return new ChainResult(loads, [], null);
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
}
