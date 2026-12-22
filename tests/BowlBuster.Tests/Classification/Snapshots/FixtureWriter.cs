using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Discs;
using BowlBuster.Landings;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Replay;
using BowlBuster.Simulation;
using System.Text.Json;

namespace BowlBuster.Tests.Classification.Snapshots;

/// <summary>
/// Writes a fixture for each outcome no committed fixture has, from landings placed in a recording's heaps. It only runs
/// when asked for by name, and never changes a fixture that exists.
/// </summary>
/// <remarks>
/// Set <c>BOWLBUSTER_RECORDING</c> to a recording's folder and <c>BOWLBUSTER_DISC</c> to the game's files, then run the
/// test project with <c>-explicit only -class BowlBuster.Tests.Classification.Snapshots.FixtureWriter</c>.
/// </remarks>
public class FixtureWriter(ITestOutputHelper output)
{
    private const uint SphereAlignment = 0x10;
    private const uint SphereResidue = 0xC;
    private const int MostPerKind = 6000;
    private const int MostPerBlock = 1000;
    private const int MostTries = 20;

    private static readonly PlatformProfile Profile = PlatformProfile.XboxNtscU;

    private readonly RuleCatalog rules = RuleCatalog.Load(Path.Combine(AppContext.BaseDirectory, "catalog"), Profile);
    private readonly HashSet<string> covered = [];
    private readonly Dictionary<string, (int Tries, string Why)> refused = [];

    [Fact(Explicit = true)]
    public void WriteMissing()
    {
        (string landings, string results) = FixtureFiles.Source();
        Directory.CreateDirectory(landings);
        Directory.CreateDirectory(results);
        foreach (string name in FixtureFiles.Names(results))
            covered.UnionWith(Outcomes(JsonSerializer.Deserialize<LandingResult>(File.ReadAllText(FixtureFiles.In(results, name)), LandingFixture.Json)!));

        ReadLog log = new();
        foreach (SimulatedLoad load in Loads(log))
        {
            Recorder recorder = new(rules, log, load);
            foreach (uint sphere in Spheres(load.Landing!.Memory))
            {
                (Landing landing, LandingResult result) = recorder.Classify(sphere);
                string[] added = [.. Outcomes(result).Where(outcome => !covered.Contains(outcome) && refused.GetValueOrDefault(outcome).Tries < MostTries)];
                if (added.Length is 0) continue;

                LandingFixture fixture = recorder.FixtureOf(landing);
                string json = JsonSerializer.Serialize(result, LandingFixture.Json);
                string? why = !IsSmall(fixture) ? "too large" : Replayed(fixture) != json ? "doesn't replay" : null;
                if (why is not null)
                {
                    foreach (string outcome in added) refused[outcome] = (refused.GetValueOrDefault(outcome).Tries + 1, why);
                    continue;
                }

                Write(FixtureFiles.In(landings, added[0]), JsonSerializer.Serialize(fixture, LandingFixture.Json));
                Write(FixtureFiles.In(results, added[0]), json);
                covered.UnionWith(added);
            }
        }

        string[] missing = [.. rules.Rules.SelectMany(static rule => rule.Outcomes.Select(outcome => $"{rule.Id}.{outcome.Id}")).Where(outcome => !covered.Contains(outcome))];
        output.WriteLine($"{covered.Count} outcomes have a fixture; {missing.Length} have none: {string.Join(", ", missing.Select(outcome => refused.TryGetValue(outcome, out var last) ? $"{outcome} ({last.Why})" : outcome))}");
    }

    private static void Write(string path, string json)
    {
        using StreamWriter file = new(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write });
        file.Write(json + "\n");
    }

    private string? Replayed(LandingFixture fixture)
    {
        LandingFixture read = JsonSerializer.Deserialize<LandingFixture>(JsonSerializer.Serialize(fixture, LandingFixture.Json), LandingFixture.Json)!;
        try
        {
            return JsonSerializer.Serialize(read.Classify(rules), LandingFixture.Json);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsSmall(LandingFixture fixture) =>
        fixture.Values.Sum(static value => value.Bytes.Length / 2) <= LandingFixture.MostBytes && fixture.Values.All(static value => value.Bytes.Length / 2 <= LandingFixture.LongestValue);

    private static IEnumerable<string> Outcomes(LandingResult result) => result.Fields
        .SelectMany(static field => field.Affected.Prepend(field))
        .Prepend<RulingResult>(result.Render)
        .Where(static ruling => ruling.Rule is not null && ruling.Outcome is not null)
        .Select(static ruling => $"{ruling.Rule}.{ruling.Outcome}")
        .Distinct();

    /// <summary>A landing of each load of the recording, after the load it starts with.</summary>
    private static IEnumerable<SimulatedLoad> Loads(ReadLog log)
    {
        string folder = Environment.GetEnvironmentVariable("BOWLBUSTER_RECORDING") ?? throw new InvalidOperationException("BOWLBUSTER_RECORDING names no recording.");
        string disc = Environment.GetEnvironmentVariable("BOWLBUSTER_DISC") ?? throw new InvalidOperationException("BOWLBUSTER_DISC names no game files.");
        LoggedCaptures captures = new(new FileCaptureSource(folder), log);
        Recording recording = RecordingDirectory.Read(folder, Vocabulary.Load(Path.Combine(AppContext.BaseDirectory, "catalog")));
        ValidatedRecording validated = new ReplayValidator(Profile, captures).Validate(recording).Recording ?? throw new InvalidOperationException("The recording doesn't replay.");
        LoadKey[] keys = [.. recording.Segments.SelectMany(static segment => segment.Loads).Where(static load => load.Load is not null && load.Heap.Requests.Count > 0).Select(static load => load.Key).Distinct()];
        ChainSimulator simulator = new(Profile, new RecordingLibrary([validated]), captures, log.Layers = new LoggedLayers(new DiscLayers(disc, Profile), log));

        return keys.SelectMany(key => simulator.Simulate(new ChainPlan(new LoadNumber(4), [keys[0], key])).Loads.Skip(1)).Where(static load => load.Landing is not null);
    }

    /// <summary>Sphere addresses the allocator can give whose write reaches a block, spread over the first blocks of each kind.</summary>
    private static IEnumerable<uint> Spheres(LandingMemory memory)
    {
        uint reach = Profile.Footprint.Words.Where(static word => word.Written is not null).Max(static word => word.Offset);
        Dictionary<string, int> placed = [];

        foreach (PlacedBlock block in memory.Live.Where(static block => block.Position is 1))
        {
            if (memory.Name(block.Address) is not { } name || name is LayerAssetName or LayerPaddingName or LayerSlackName or UnknownRegionName or ParticlePoolName) continue;

            string kind = name switch
            {
                LiveObjectName live => live.Type.Name,
                PointerEntryName pointer => pointer.Array,
                RecordArrayName records => records.Array,
                _ => name.GetType().Name,
            };
            uint first = block.Address - reach;
            uint step = SphereAlignment * (((block.Size + reach) / SphereAlignment / MostPerBlock) + 1);
            for (uint sphere = first + ((SphereResidue - first) & (SphereAlignment - 1)); sphere < block.End; sphere += step)
            {
                int count = placed[kind] = placed.GetValueOrDefault(kind) + 1;
                if (count > MostPerKind) break;
                yield return sphere;
            }
        }
    }

    /// <summary>
    /// What has been read since the log was cleared.
    /// </summary>
    private sealed class ReadLog
    {
        public Dictionary<(int Capture, uint Address), byte[]> Values { get; } = [];

        public Dictionary<uint, AssetRef> Assets { get; } = [];

        public HashSet<string> Directories { get; } = [];

        public LoggedLayers? Layers { get; set; }

        public bool IsPaused { get; set; }

        public void Clear()
        {
            Values.Clear();
            Assets.Clear();
            Directories.Clear();
        }
    }

    private sealed class LoggedCaptures(ICaptureSource inner, ReadLog log) : ICaptureSource
    {
        private readonly Dictionary<string, LoggedCapture> found = [];

        public ILoadCapture? Find(string recordingId, string captureId)
        {
            if (found.TryGetValue(captureId, out LoggedCapture? capture)) return capture;
            return inner.Find(recordingId, captureId) is { } read ? found[captureId] = new LoggedCapture(found.Count, read, log) : null;
        }
    }

    private sealed class LoggedCapture(int index, ILoadCapture inner, ReadLog log) : ILoadCapture
    {
        public int Index => index;

        public uint HeapTop => inner.HeapTop;

        public bool TryRead(uint address, Span<byte> destination)
        {
            if (!inner.TryRead(address, destination)) return false;

            if (!log.IsPaused && (!log.Values.TryGetValue((index, address), out byte[]? longest) || longest.Length < destination.Length))
                log.Values[(index, address)] = destination.ToArray();
            return true;
        }
    }

    private sealed class LoggedLayers(ILayerSource inner, ReadLog log) : ILayerSource
    {
        public bool TryRead(LayerId layer, uint blockSize, uint offset, Span<byte> destination) => inner.TryRead(layer, blockSize, offset, destination);

        public RegionName? Name(LayerId layer, uint blockSize, uint offset) => inner.Name(layer, blockSize, offset);

        public AssetRef? FindAsset(IReadOnlyList<string> archives, uint id)
        {
            AssetRef? asset = inner.FindAsset(archives, id);
            if (asset is { } found && !log.IsPaused) log.Assets[id] = found;
            return asset;
        }

        public IReadOnlyList<AssetRef>? DirectoryOf(string archive)
        {
            log.Directories.Add(archive);
            return inner.DirectoryOf(archive);
        }
    }

    /// <summary>
    /// Classifies landings in one load's memory and keeps what each read.
    /// </summary>
    private sealed class Recorder
    {
        private readonly ReadLog log;
        private readonly SimulatedLoad load;
        private readonly Classifier classifier;
        private readonly LandingMemory memory;
        private readonly LoadContext[] loads;
        private readonly List<FixtureAnswer> answers = [];
        private readonly Dictionary<uint, LandingRegion> outside = [];

        public Recorder(RuleCatalog rules, ReadLog log, SimulatedLoad load)
        {
            this.log = log;
            this.load = load;
            memory = load.Landing!.Memory;
            string[][] archives = [.. Enumerable.Range(0, load.Position + 1).Select(position => (string[])[.. memory.Live
                .Where(block => block.Position == position).Select(static block => block.Request.Layer?.Archive).OfType<string>().Distinct()])];
            loads = [.. archives.Select((names, position) => new LoadContext(memory.CaptureOf(position), names))];
            classifier = new(rules, Profile, ScanAnswers.Record(answers, scan =>
            {
                log.IsPaused = true;
                try
                {
                    return scan();
                }
                finally
                {
                    log.IsPaused = false;
                }
            }));
        }

        /// <summary>Classifies the landing of a sphere, logging what that reads.</summary>
        public (Landing Landing, LandingResult Result) Classify(uint sphere)
        {
            log.Clear();
            answers.Clear();
            outside.Clear();

            Landing landing = FixtureLanding.Build(Profile, log.Layers!, new(0, sphere), load.Landing!.Heap, memory.Live, loads, address => outside[address] = Between(address));
            return (landing, LandingResult.Of(classifier.Classify(landing, load.Source!.Load.Key.Scene)));
        }

        /// <summary>The fixture of the landing that was classified last.</summary>
        public LandingFixture FixtureOf(Landing landing)
        {
            FixtureValue[] values =
            [
                .. log.Values.SelectMany(read => loads.Index()
                    .Where(held => held.Item.Capture is LoggedCapture capture && capture.Index == read.Key.Capture)
                    .Select(held => new FixtureValue(held.Index, read.Key.Address, Convert.ToHexString(read.Value))))
                    .OrderBy(static value => value.Position).ThenBy(static value => value.Address),
            ];
            FixtureDirectory[] directories = [.. landing.Fields.Select(static field => field.Name).OfType<AssetDirectoryName>()
                .GroupBy(static name => name.Archive)
                .Select(hit => new FixtureDirectory(hit.Key, log.Layers!.DirectoryOf(hit.Key)!.Count, hit.DistinctBy(static name => name.Record)
                    .ToDictionary(static name => name.Record, static name => FixtureAsset.Of(name.Asset))))];

            return new(
                load.Source!.Load.Key.Scene, landing.Sphere, landing.Heap, [.. Involved(landing, values).Select(FixtureBlock.Of)],
                [.. outside.OrderBy(static at => at.Key).Select(static at => new FixtureOutside(at.Key, at.Value.Kind, at.Value.Offset, at.Value.Block is { } block ? FixtureBlock.Of(block) : null))],
                [.. loads.Select(static context => context.Archives)], values, [.. log.Assets.Values.Select(FixtureAsset.Of).OrderBy(static asset => asset.Id)], directories,
                [.. answers.Distinct()]);
        }

        /// <summary>The live blocks the landing touches, a value was read from, or a value points into.</summary>
        private IEnumerable<PlacedBlock> Involved(Landing landing, FixtureValue[] values)
        {
            HashSet<(int, int)> touched = [.. landing.Words.Select(static word => word.Region.Block).Concat(landing.Fields.Select(static field => field.Region.Block)).OfType<PlacedBlock>().Select(static block => (block.Position, block.Op))];
            (int Position, uint Address)[] recorded =
            [
                .. values.Select(static value => (value.Position, value.Address)),
                .. values.Where(static value => value.Bytes.Length is 2 * sizeof(uint)).Select(static value => (value.Position, BitConverter.ToUInt32(Convert.FromHexString(value.Bytes)))),
            ];

            return memory.Live.Where(block => touched.Contains((block.Position, block.Op))
                || recorded.Any(at => at.Position == block.Position && at.Address >= block.Request.Address && at.Address - block.Request.Address < block.Size));
        }

        private LandingRegion Between(uint address)
        {
            PlacedBlock next = memory.Live.FirstOrDefault(block => block.Address > address);
            if (next.Address is 0) return new(RegionKind.AboveHeap, null, 0);

            return address >= next.Header && address - next.Header < Profile.Heap0.HeaderAllowance
                ? new(RegionKind.Header, next, address - next.Header)
                : new(RegionKind.Padding, next, next.Address - address);
        }
    }
}
