using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Classification.Conditions;

public class StructurePredicateTests
{
    private const uint Block = 0x900000;
    private const uint Recorded = 0x500000;
    private const uint Float = 0x40833333;
    private const uint FlagsWord = 0x4C;
    private const uint WalkFlags = 0x8;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly ModelPoolShape Pool = Platform.Pools.Shapes[^1];
    private static readonly uint Header = Platform.Pools.MatrixBytes(Pool);
    private static readonly uint FirstInstance = Header + Platform.Pools.HeaderSize;

    private readonly Dictionary<uint, byte> recorded = [];

    private void Word(uint offset, uint value)
    {
        foreach ((int index, byte part) in BitConverter.GetBytes(value).Index()) recorded[Recorded + offset + (uint)index] = part;
    }

    private static uint Instance(int index) => FirstInstance + ((uint)index * Platform.Pools.InstanceSize);

    /// <summary>Evaluates a predicate on a field at an offset in a block, where the landing writes these words of it.</summary>
    private ConditionValue Evaluate(string predicate, RegionName name, uint offset, uint size, params (uint Offset, uint Value)[] writes)
    {
        PlacedBlock block = new(0, 0, Block - 0xC, Block, size, new AllocRequest(size, 16, Recorded, 0x123456));
        LandingRegion region = new(RegionKind.Block, block, offset);
        LandingMemory memory = new(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [block], [new LoadContext(new PresetCapture(recorded), [])]);
        LandingWord[] landed = [.. writes.Select(write => new LandingWord(new FootprintWord(0, 4, write.Value), Block + write.Offset, region, null, false, null))];
        Landing landing = new(new SphereAssignment(0, Block), null, new LandingHeap(0, 0, 0), landed, [], memory);

        return PredicateSet.Library.Evaluate(predicate, new FieldContext(landing, new LandingField(Block + offset, 4, region, name, []), new UnknownRegionTarget(0), Platform.Platform, "TEST"));
    }

    private ConditionValue OnModel(string predicate, params (uint Offset, uint Value)[] writes) =>
        Evaluate(predicate, new ModelInstanceName(null, 0, 0, Platform.Pools.InstanceFields[0]), 0, 0xA0, writes);

    private ConditionValue OnPooled(string predicate, int instance) =>
        Evaluate(predicate, new ModelInstanceName(Pool, instance, 0, Platform.Pools.InstanceFields[0]), Instance(instance), Platform.Pools.BlockSize(Pool));

    private ConditionValue OnWalkRecord(params (uint Offset, uint Value)[] writes) =>
        Evaluate("walk.skips-object", new WalkRecordName(0, 0, 0x4, Platform.Scene.WalkRecord.Fields.Single(static field => field.Name is "object")), 0x4, 0x400, writes);

    [Theory]
    [InlineData(0x3u, Float, "drawn")]
    [InlineData(0x3u, 0u, "disappears")]
    [InlineData(0x403u, Float, "appears")]
    [InlineData(0x403u, 0u, "undrawn")]
    [InlineData(0x2u, 0u, "undrawn")]
    public void ModelVisibility_IsWhetherTheRenderTakesItBeforeAndAfter(uint flags, uint written, string expected)
    {
        Word(FlagsWord, flags);

        Assert.Equal(expected, OnModel("model.visibility", (FlagsWord, written)).Value);
    }

    [Theory]
    [InlineData(0x0000_0003u, "false")]
    [InlineData(0x0003_0003u, "true")]
    public void HasSkeleton_TheLandingWritesTheCount_IsTheOneFromBefore(uint flagsAndBones, string expected)
    {
        Word(FlagsWord, flagsAndBones);

        Assert.Equal(expected, OnModel("model.has-skeleton", (FlagsWord, Float)).Value);
    }

    [Fact]
    public void ModelIsFree_AnInstanceOutsideThePools_NeverIs() => Assert.Equal("false", OnModel("model.is-free").Value);

    [Theory]
    [InlineData(5, "true")]
    [InlineData(2, "true")]
    [InlineData(3, "false")]
    public void ModelIsFree_AnInstanceOfAPool_IsWhetherItsFreeListHasIt(int instance, string expected)
    {
        Word(Header + 0x8, Recorded + Instance(5));
        Word(Instance(5), Recorded + Instance(2));
        Word(Instance(2), 0);

        Assert.Equal(expected, OnPooled("model.is-free", instance).Value);
    }

    [Fact]
    public void ModelIsFree_AListThatLoops_Ends()
    {
        Word(Header + 0x8, Recorded + Instance(5));
        Word(Instance(5), Recorded + Instance(5));

        Assert.Equal("false", OnPooled("model.is-free", 3).Value);
    }

    [Fact]
    public void ModelIsFree_AListTheCaptureDoesntHold_HasNoOriginalBytes() =>
        Assert.Equal(Unavailable.NoOriginalBytes, OnPooled("model.is-free", 3).Reason);

    [Theory]
    [InlineData(0x1u, "false")]
    [InlineData(0x10008u, "false")]
    [InlineData(0x20001u, "true")]
    public void WalkSkipsObject_UntouchedFlags_IsWhetherItWasRead(uint flags, string expected)
    {
        Word(WalkFlags, flags);

        Assert.Equal(expected, OnWalkRecord().Value);
    }

    [Theory]
    [InlineData(Float, "true")]
    [InlineData(0u, "false")]
    public void WalkSkipsObject_TheLandingWritesTheFlags_GoesByWhatItLeaves(uint written, string expected) =>
        Assert.Equal(expected, OnWalkRecord((WalkFlags, written)).Value);

    [Theory]
    [InlineData(0u, "false")]
    [InlineData(0x700000u, "true")]
    public void FieldWasSet_IsWhetherItHeldAnythingBut0(uint original, string expected)
    {
        Word(0, original);

        Assert.Equal(expected, Evaluate("field.was-set", new PointerEntryName("act_ents", 0, null), 0, 0x40, (0, Float)).Value);
    }

    [Fact]
    public void FieldWasSet_BytesNothingHolds_HasNoOriginalBytes() =>
        Assert.Equal(Unavailable.NoOriginalBytes, Evaluate("field.was-set", new PointerEntryName("act_ents", 0, null), 0, 0x40).Reason);

    [Theory]
    [InlineData("model.visibility")]
    [InlineData("model.has-skeleton")]
    [InlineData("model.is-free")]
    [InlineData("walk.skips-object")]
    public void Evaluate_AFieldOfSomethingElse_Throws(string predicate) =>
        Assert.Throws<ArgumentException>(() => Evaluate(predicate, new PointerEntryName("act_ents", 0, null), 0, 0x40));
}
