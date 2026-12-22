using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using System.Text.Json;

namespace BowlBuster.Tests.Classification.Snapshots;

/// <summary>
/// One landing in a recorded heap, with only what classifying it reads: the blocks it involves, the values of the fields
/// it looks at, its assets' names, and the answers of the predicates that scan a whole scene. It never holds a block's
/// contents.
/// </summary>
internal sealed record LandingFixture(
    string Scene,
    SphereAssignment Sphere,
    LandingHeap Heap,
    IReadOnlyList<FixtureBlock> Blocks,
    IReadOnlyList<FixtureOutside> Outside,
    IReadOnlyList<IReadOnlyList<string>> Archives,
    IReadOnlyList<FixtureValue> Values,
    IReadOnlyList<FixtureAsset> Assets,
    IReadOnlyList<FixtureDirectory> Directories,
    IReadOnlyList<FixtureAnswer> Answers)
{
    /// <summary>The most bytes of the game's memory a fixture may hold.</summary>
    public const int MostBytes = 256;

    /// <summary>The most bytes one value may hold, which is the longest field a rule reads.</summary>
    public const int LongestValue = 16;

    public static JsonSerializerOptions Json { get; } = new(LandingResult.JsonOptions) { WriteIndented = true, NewLine = "\n" };

    private static readonly PlatformProfile Profile = PlatformProfile.XboxNtscU;

    /// <summary>
    /// Classifies the landing by the repository's rules.
    /// </summary>
    public LandingResult Classify(RuleCatalog catalog)
    {
        PlacedBlock[] blocks = [.. Blocks.Select(static block => block.ToBlock())];
        LoadContext[] loads = [.. Archives.Select((archives, position) => new LoadContext(new Capture([.. Values.Where(value => value.Position == position)]), archives))];
        FixtureAssets layers = new(Assets, Directories);
        Dictionary<uint, LandingRegion> outside = Outside.ToDictionary(static at => at.Address, static at => new LandingRegion(at.Kind, at.Block?.ToBlock(), at.Offset));

        Landing landing = FixtureLanding.Build(Profile, layers, Sphere, Heap, blocks, loads, address => outside[address]);

        return LandingResult.Of(new Classifier(catalog, Profile, ScanAnswers.Replay(Answers)).Classify(landing, Scene));
    }

    private sealed class Capture(IReadOnlyList<FixtureValue> values) : ILoadCapture
    {
        private readonly Dictionary<uint, byte> bytes = values
            .SelectMany(static value => Convert.FromHexString(value.Bytes).Select((part, index) => (Address: value.Address + (uint)index, Value: part)))
            .DistinctBy(static part => part.Address)
            .ToDictionary(static part => part.Address, static part => part.Value);

        public uint HeapTop => uint.MaxValue;

        public bool TryRead(uint address, Span<byte> destination)
        {
            for (int index = 0; index < destination.Length; index++)
                if (!bytes.TryGetValue(address + (uint)index, out destination[index])) return false;

            return true;
        }
    }

    private sealed class FixtureAssets(IReadOnlyList<FixtureAsset> assets, IReadOnlyList<FixtureDirectory> directories) : ILayerSource
    {
        public bool TryRead(LayerId layer, uint blockSize, uint offset, Span<byte> destination) => false;

        public RegionName? Name(LayerId layer, uint blockSize, uint offset) => null;

        public AssetRef? FindAsset(IReadOnlyList<string> archives, uint id) => assets.FirstOrDefault(asset => asset.Id == id)?.ToRef();

        public IReadOnlyList<AssetRef>? DirectoryOf(string archive) => directories.FirstOrDefault(directory => directory.Archive == archive)?.ToAssets();
    }
}

/// <summary>A block, at its simulated address and where its recording had it.</summary>
internal sealed record FixtureBlock(int Position, int Op, uint Header, uint Address, uint Size, uint Recorded, uint Requested, uint Alignment, uint Caller)
{
    public PlacedBlock ToBlock() => new(Position, Op, Header, Address, Size, new AllocRequest(Requested, Alignment, Recorded, Caller));

    public static FixtureBlock Of(PlacedBlock block) =>
        new(block.Position, block.Op, block.Header, block.Address, block.Size, block.Request.Address, block.Request.Size, block.Request.Alignment, block.Request.Caller);
}

/// <summary>What lies at an address outside every live block.</summary>
internal sealed record FixtureOutside(uint Address, RegionKind Kind, uint Offset, FixtureBlock? Block);

/// <summary>A value classifying the landing reads, at its address in the recording of the load at a position.</summary>
internal sealed record FixtureValue(int Position, uint Address, string Bytes);

/// <summary>An asset classifying the landing looks up.</summary>
internal sealed record FixtureAsset(uint Id, string Name, string Class)
{
    public AssetRef ToRef() => new(Id, Name, typeof(EvilHop.Assets.BaseAsset).Assembly.GetType(Class, throwOnError: true)!);

    public static FixtureAsset Of(AssetRef asset) => new(asset.Id, asset.Name, asset.Class.FullName!);
}

/// <summary>An archive's asset directory: how many records it has, and the assets of those the landing hits.</summary>
internal sealed record FixtureDirectory(string Archive, int Count, IReadOnlyDictionary<int, FixtureAsset> Records)
{
    public IReadOnlyList<AssetRef> ToAssets() => [.. Enumerable.Range(0, Count).Select(index => Records.TryGetValue(index, out FixtureAsset? asset) ? asset.ToRef() : default)];
}

/// <summary>What a predicate that scans the scene gave for a field, whose object is known by its ID.</summary>
internal sealed record FixtureAnswer(string Predicate, uint Field, uint? Id, string? Value, Unavailable? Reason);
