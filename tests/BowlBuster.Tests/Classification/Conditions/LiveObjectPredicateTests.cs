using BowlBuster.Classification;
using BowlBuster.Classification.Conditions;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Classification.Conditions;

public class LiveObjectPredicateTests
{
    private const uint Object = 0x900000;
    private const uint Recorded = 0x500000;
    private const uint Float = 0x40833333;
    private const uint Pointer = 0x700000;
    private const uint EnabledFlag = 0x0001_0000;
    private const uint PersistentFlag = 0x0002_0000;
    private const uint Header = 0x8;
    private const uint LinksWord = 0xC;
    private const uint Handler = 0x10;
    private const uint MotionAsset = 0xF0;
    private const uint Drives = 0x1E4;
    private const uint Asset = 0x14;
    private const byte Triggers = 0x01;
    private const byte Platforms = 0x06;
    private const byte Groups = 0x11;
    private const byte Counters = 0x16;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;

    /// <summary>A landing's field in an object that holds these words, where the landing writes these others.</summary>
    private static FieldContext Context(byte type, IEnumerable<(uint Offset, uint Value)> words, params (uint Offset, uint Value)[] writes)
    {
        LiveType live = Platform.Live.Find(type)!;
        Dictionary<uint, byte> bytes = words
            .SelectMany(static word => BitConverter.GetBytes(word.Value).Select((value, index) => (Address: Recorded + word.Offset + (uint)index, Value: value)))
            .ToDictionary(static pair => pair.Address, static pair => pair.Value);
        PlacedBlock block = new(0, 0, Object - 0xC, Object, 0x1000, new AllocRequest(0x1000, 16, Recorded, 0x123456));
        LandingRegion region = new(RegionKind.Block, block, 0);
        LandingMemory memory = new(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [block], [new LoadContext(new PresetCapture(bytes), [])]);
        LandingWord[] landed = [.. writes.Select(write => new LandingWord(new FootprintWord(0, 4, write.Value), Object + write.Offset, region, null, false, null))];
        LandingField field = new(Object, 4, region, new LiveObjectName(live, 0, 0x1234, null, 0, live.Fields[0]), []);

        return new(new Landing(new SphereAssignment(0, Object), null, new LandingHeap(0, 0, 0), landed, [], memory), field, new UnknownRegionTarget(0), Platform.Platform, "TEST");
    }

    private static string? Value(string predicate, FieldContext context) => PredicateSet.Library.Evaluate(predicate, context).Value;

    [Theory]
    [InlineData(Counters, EnabledFlag, "true")]
    [InlineData(Counters, 0u, "false")]
    [InlineData(Groups, EnabledFlag, "false")]
    public void GetsExitEvents_UntouchedHeader_IsAnEnabledObjectThatIsntAGroup(byte type, uint flags, string expected) =>
        Assert.Equal(expected, Value("object.gets-exit-events", Context(type, [(Header, flags | type)])));

    [Theory]
    [InlineData(Groups, 0u, Float, "true")]
    [InlineData(Counters, EnabledFlag, 0u, "false")]
    public void GetsExitEvents_TheLandingWritesTheHeader_GoesByWhatItLeaves(byte type, uint flags, uint written, string expected) =>
        Assert.Equal(expected, Value("object.gets-exit-events", Context(type, [(Header, flags | type)], (Header, written))));

    [Fact]
    public void Evaluate_TheLandingWritesAllItReads_NeedsNoOriginalBytes() =>
        Assert.Equal("true", Value("object.gets-exit-events", Context(Counters, [], (Header, Float))));

    [Fact]
    public void Evaluate_BytesNothingHolds_HasNoOriginalBytes() =>
        Assert.Equal(Unavailable.NoOriginalBytes, PredicateSet.Library.Evaluate("object.gets-exit-events", Context(Counters, [])).Reason);

    [Fact]
    public void Evaluate_AFieldOfNoLiveObject_Throws()
    {
        FieldContext context = Context(Counters, []);

        Assert.Throws<ArgumentException>(() => PredicateSet.Library.Evaluate("object.links", context with { Field = context.Field with { Name = null } }));
    }

    [Theory]
    [InlineData(0u, "false")]
    [InlineData(0x28A000u, "true")]
    public void HasVtable_IsWhetherTheWordHeldOneBefore(uint vtable, string expected) =>
        Assert.Equal(expected, Value("object.has-vtable", Context(Counters, [(0, vtable)], (0, Float))));

    [Theory]
    [InlineData(0x12E710u, "true")]
    [InlineData(0x146B60u, "false")]
    public void HandlerReadsVtable_IsTheElementsHandler(uint handler, string expected) =>
        Assert.Equal(expected, Value("handler.reads-vtable", Context(0x51, [(Handler, handler)])));

    [Theory]
    [InlineData(0u, 0u, "none")]
    [InlineData(0x300u, 0u, "unset")]
    [InlineData(0x300u, Pointer, "intact")]
    public void Links_Untouched_IsWhatTheCountAndThePointerSay(uint header, uint links, string expected) =>
        Assert.Equal(expected, Value("object.links", Context(Counters, [(Header, header), (LinksWord, links)])));

    [Theory]
    [InlineData(Header, Float, "intact")]
    [InlineData(Header, 0u, "none")]
    [InlineData(LinksWord, Float, "overwritten")]
    [InlineData(LinksWord, 0u, "unset")]
    public void Links_WrittenOver_IsWhatTheLandingLeaves(uint offset, uint written, string expected) =>
        Assert.Equal(expected, Value("object.links", Context(Counters, [(Header, 0x300), (LinksWord, Pointer)], (offset, written))));

    [Theory]
    [InlineData(EnabledFlag, 0u, "true")]
    [InlineData(EnabledFlag, 0xFEu, "true")]
    [InlineData(EnabledFlag, 1u, "false")]
    [InlineData(0u, 0u, "false")]
    public void TriggerIsScanned_IsAnEnabledTriggerWithoutTheDirectionGate(uint flags, uint assetFlags, string expected) =>
        Assert.Equal(expected, Value("trigger.is-scanned", Context(Triggers, [(Header, flags), (Asset, Recorded + 0x800), (0x88C, assetFlags)])));

    [Fact]
    public void TriggerIsScanned_TheLandingEnablesTheTrigger_IsScanned() =>
        Assert.Equal("true", Value("trigger.is-scanned", Context(Triggers, [(Header, 0), (Asset, Recorded + 0x800), (0x88C, 0)], (Header, Float))));

    [Theory]
    [InlineData(Platforms, PersistentFlag, "2")]
    [InlineData(Counters, PersistentFlag, "25")]
    [InlineData(Counters, EnabledFlag, "0")]
    [InlineData(0x33, PersistentFlag, "0")]
    [InlineData(0x18, PersistentFlag, "unknown")]
    public void SavedBits_IsTheWidthOfAPersistentObjectsType(byte type, uint flags, string expected) =>
        Assert.Equal(expected, Value("object.saved-bits", Context(type, [(Header, flags | type)], (Header, Float))));

    [Theory]
    [InlineData(0u, Float, "gained")]
    [InlineData(EnabledFlag, 0u, "lost")]
    [InlineData(EnabledFlag, Float, "same")]
    [InlineData(0u, 0u, "same")]
    public void FlagEnabled_ComparesTheBitBeforeAndAfter(uint before, uint written, string expected) =>
        Assert.Equal(expected, Value("flag.enabled", Context(Counters, [(Header, before)], (Header, written))));

    [Theory]
    [InlineData(0x09u, "true")]
    [InlineData(0x01u, "false")]
    [InlineData(0x19u, "false")]
    [InlineData(0x49u, "false")]
    public void CastsShadow_IsTheSimpleShadowFlagWithoutTheOtherPaths(uint flags, string expected) =>
        Assert.Equal(expected, Value("entity.casts-shadow", Context(Platforms, [(0x18, flags << 16)])));

    [Theory]
    [InlineData(0x100u, "true")]
    [InlineData(0xFE00u, "false")]
    public void EntityMoves_IsTheFirstPhysicsFlag(uint flags, string expected) =>
        Assert.Equal(expected, Value("entity.moves", Context(Platforms, [(0x1C, flags)])));

    [Theory]
    [InlineData(0u, "false")]
    [InlineData(Pointer, "true")]
    public void HasDriver_IsWhetherThePointerIsSet(uint driver, string expected) =>
        Assert.Equal(expected, Value("entity.has-driver", Context(Platforms, [(0xC0, driver)])));

    [Theory]
    [InlineData(0u, "false")]
    [InlineData(Pointer, "true")]
    public void HasModel_IsWhetherThePointerIsSet(uint model, string expected) =>
        Assert.Equal(expected, Value("entity.has-model", Context(Platforms, [(0x2C, model)])));

    [Theory]
    [InlineData(1u, "false")]
    [InlineData(2u, "false")]
    [InlineData(4u, "true")]
    public void BoundIsBox_IsTheOrientedBoxAlone(uint type, string expected) =>
        Assert.Equal(expected, Value("bound.is-box", Context(Platforms, [(0x8C, type)])));

    [Theory]
    [InlineData(0u, "slides")]
    [InlineData(1u, "rotates")]
    [InlineData(2u, "rotates")]
    [InlineData(4u, "rotates")]
    [InlineData(5u, "scales")]
    [InlineData(6u, "scales")]
    [InlineData(7u, "rotates")]
    [InlineData(0xFFu, "rotates")]
    public void MechMotion_ByTheAssetsTypeByte_IsWhetherItEverTurns(uint type, string expected) =>
        Assert.Equal(expected, Value("mech.motion", Context(Platforms, [(MotionAsset, Recorded + 0x800), (0x804, type)])));

    [Fact]
    public void MechMotion_AnAssetNothingHolds_HasNoOriginalBytes() =>
        Assert.Equal(Unavailable.NoOriginalBytes, PredicateSet.Library.Evaluate("mech.motion", Context(Platforms, [(MotionAsset, Pointer)])).Reason);

    /// <summary>The drive's timers and shares, then the entity that just left and the one riding, in the layout's order from <c>drv.otm</c>.</summary>
    private static IEnumerable<(uint Offset, uint Value)> Drive(float oldLength, float oldLeft, float oldShare, float length, float left, float share, uint old, uint current) =>
        [.. new[] { oldLength, oldLeft, oldShare, length, left, share }.Select(BitConverter.SingleToUInt32Bits).Concat([old, current]).Index().Select(static word => (Drives + (uint)(4 * word.Index), word.Item))];

    [Theory]
    [InlineData(0f, 0f, 0f, 0f, 0f, 0f, 0u, 0u, "idle")]
    [InlineData(0f, 0f, 0f, 0f, 0f, 1f, 0u, 0u, "idle")]
    [InlineData(0f, 0f, 0f, 0f, 0f, 0f, 0u, Pointer, "idle")]
    [InlineData(0f, 0f, 1f, 0f, 0f, 0f, Pointer, 0u, "idle")]
    [InlineData(1f, 0.01f, 1f, 0f, 0f, 0f, Pointer, 0u, "idle")]
    [InlineData(0f, 0.5f, 1f, 0f, 0f, 0f, Pointer, 0u, "idle")]
    [InlineData(1f, 0.5f, 0.5f, 0f, 0f, 0f, Pointer, 0u, "reads")]
    [InlineData(0f, 0f, 0f, 0f, 0f, 1f, 0u, Pointer, "reads")]
    [InlineData(0f, 0f, 0f, 1f, 0.5f, 0f, 0u, Pointer, "reads")]
    [InlineData(0f, 0f, 0f, 1f, 0.01f, 0f, 0u, Pointer, "reads")]
    [InlineData(0f, 0f, 0f, 0f, 0f, 1f, Pointer, 0u, "faults")]
    public void DriveUpdate_Untouched_GoesByTheSharesAndThePointers(
        float oldLength, float oldLeft, float oldShare, float length, float left, float share, uint old, uint current, string expected) =>
        Assert.Equal(expected, Value("drive.update", Context(Platforms, Drive(oldLength, oldLeft, oldShare, length, left, share, old, current))));

    [Theory]
    [InlineData(1f, 0x200u, Float, "faults")]
    [InlineData(1f, 0x200u, 0u, "idle")]
    [InlineData(0f, 0x200u, Float, "idle")]
    [InlineData(1f, 0x1FCu, Float, "reads")]
    public void DriveUpdate_APointerWrittenOver_FaultsOnlyWhereItIsRead(float share, uint offset, uint written, string expected) =>
        Assert.Equal(expected, Value("drive.update", Context(Platforms, Drive(0, 0, 0, 0, 0, share, 0, Pointer), (offset, written))));

    [Fact]
    public void DriveUpdate_TheLandingGivesANullPointerAShare_Faults() =>
        Assert.Equal("faults", Value("drive.update", Context(Platforms, Drive(0, 0, 0, 0, 0, 0, 0, 0), (0x1F4, Float), (0x1F8, Float), (0x1FC, Float))));
}
