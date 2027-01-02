using BowlBuster.Classification;
using BowlBuster.Classification.Conditions;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Classification.Conditions;

public class BucketAddTests
{
    private const uint Sphere = 0x900000;
    private const uint Recorded = 0x500000;
    private const uint HeapTop = 0x920000;
    private const uint Heap = 0x700000;
    private const uint Code = 0x12F9CE;
    private const uint Unmapped = 0x40833333;
    private const uint Allocated = 0x1500000;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private readonly BucketAdd predicate = new(Platform);

    /// <summary>A landing on a stale instance that holds these values, each at its recorded address.</summary>
    private static ConditionContext Context(IEnumerable<(uint Offset, uint Value, int Size)> fields, uint size = 0x1000, uint caller = 0x123456, uint top = HeapTop, IReadOnlyList<LandingWord>? words = null)
    {
        Dictionary<uint, byte> bytes = fields
            .SelectMany(static field => BitConverter.GetBytes(field.Value).Take(field.Size).Select((value, index) => (Address: Recorded + field.Offset + (uint)index, Value: value)))
            .ToDictionary(static pair => pair.Address, static pair => pair.Value);
        PlacedBlock block = new(0, 0, Sphere - 0xC, Sphere, size, new AllocRequest(size, 16, Recorded, caller));
        LandingMemory memory = new(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [block], [new LoadContext(new PresetCapture(bytes), [])]);

        return new(new Landing(new SphereAssignment(0, Sphere), null, new LandingHeap(top, top, 0), words ?? [], [], memory), Platform.Platform, "TEST");
    }

    private static ConditionContext Instance(uint flags, uint bones, uint data, uint matrix) =>
        Context([(0x10, data, 4), (0x4C, flags, 2), (0x4E, bones, 1), (0x54, matrix, 4)]);

    [Theory]
    [InlineData(0x0000u, "returns")]
    [InlineData(0x0400u, "returns")]
    [InlineData(0x0401u, "returns")]
    [InlineData(0x0001u, "culled-writes")]
    [InlineData(0x3333u, "culled-writes")]
    public void Evaluate_ByFlags_ReturnsUnlessOnlyTheDrawnBitIsSet(uint flags, string expected) =>
        Assert.Equal(expected, predicate.Evaluate(Instance(flags, 1, Heap, Heap)).Value);

    [Theory]
    [InlineData(Heap, "culled-writes")]
    [InlineData(Unmapped, "culled-faults")]
    [InlineData(Code, "culled-faults")]
    [InlineData(Allocated, "unsettled")]
    [InlineData(0xFFFFFFF0u, "culled-faults")]
    public void Evaluate_WithBones_DependsOnTheSphereItWrites(uint data, string expected) =>
        Assert.Equal(expected, predicate.Evaluate(Instance(1, 0xFF, data, Unmapped)).Value);

    [Theory]
    [InlineData(0x3F800000u, Unmapped, "culled-faults")]
    [InlineData(0x7FC00000u, Unmapped, "in-view-faults")]
    [InlineData(0xFF800000u, Unmapped, "in-view-faults")]
    [InlineData(0x7FC00000u, Heap, "culled-writes")]
    public void Evaluate_ByTheBox_FaultsInViewWhenItIsNotFinite(uint last, uint data, string expected)
    {
        IEnumerable<(uint, uint, int)> box = Enumerable.Range(0, 6).Select(index => (0x64 + (4 * (uint)index), index is 5 ? last : 0u, 4));

        Assert.Equal(expected, predicate.Evaluate(Context([(0x10, data, 4), (0x4C, 1, 2), (0x4E, 1, 1), .. box])).Value);
    }

    [Theory]
    [InlineData(Heap, Heap, "unculled-writes")]
    [InlineData(Heap, Code, "unculled-writes")]
    [InlineData(Heap, Unmapped, "unculled-faults")]
    [InlineData(Unmapped, Heap, "unculled-faults")]
    [InlineData(Code, Heap, "unculled-faults")]
    [InlineData(Heap, Allocated, "unsettled")]
    [InlineData(Allocated, Unmapped, "unculled-faults")]
    public void Evaluate_WithoutBones_DependsOnTheMatrixToo(uint data, uint matrix, string expected) =>
        Assert.Equal(expected, predicate.Evaluate(Instance(1, 0, data, matrix)).Value);

    [Fact]
    public void Evaluate_AboveTheHeap_IsAboveHeap() =>
        Assert.Equal("above-heap", predicate.Evaluate(Context([], top: Sphere)).Value);

    [Theory]
    [InlineData(null, "no-original-bytes")]
    [InlineData(0u, "above-heap")]
    public void Evaluate_AboveTheHeapOnAnEarlierFillersBlock_DependsOnWhetherTheRenderReadsIt(uint? written, string expected)
    {
        PlacedBlock leftover = new(1, 0, Sphere - 0xC, Sphere, 0x1000, new AllocRequest(0x1000, 16, Recorded, 0x123456));
        LandingWord word = new(new FootprintWord(0x4C, 2, written), Sphere + 0x4C, new LandingRegion(RegionKind.AboveHeap, leftover, 0x4C), null, false, null);

        Assert.Equal(expected, predicate.Evaluate(Context([], top: Sphere, words: [word])).Value);
    }

    [Fact]
    public void Evaluate_NoFlags_HasNoOriginalBytes() =>
        Assert.Equal("no-original-bytes", predicate.Evaluate(Context([], size: 0x40)).Value);

    [Fact]
    public void Evaluate_ReturnsWithoutThePointer_NeedsOnlyTheFlags() =>
        Assert.Equal("returns", predicate.Evaluate(Context([(0x4C, 0, 2)])).Value);

    [Fact]
    public void Evaluate_AMatrix_IsVolatile() =>
        Assert.Equal("volatile", predicate.Evaluate(Context([], size: 0x200, caller: Platform.Sites.ModelInstance)).Value);
}
