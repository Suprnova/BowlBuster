using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Landings;
using BowlBuster.Tests.Recordings;
using EvilHop.Assets;

namespace BowlBuster.Tests.Classification.Conditions;

public class AssetPredicateTests
{
    private const uint Asset = 0x900000;
    private const uint AssetRecorded = 0x500000;
    private const uint SceneRecorded = 0x600000;
    private const uint SimpsRecorded = 0x601000;
    private const uint BasesRecorded = 0x602000;
    private const uint UpdatesRecorded = 0x603000;
    private const uint LiveRecorded = 0x610000;
    private const uint LiveSize = 0x200;
    private const uint SimpUpdatesSite = 0x99932;

    private const uint AssetId = 0x1234;
    private const uint OtherId = 0x5678;
    private const uint Float = 0x40833333;
    private const uint Header = 0x4;
    private const uint Body = 0x8;
    private const uint Enabled = 0x1;
    private const uint Persistent = 0x2;
    private const uint Suppressed = 0x40;
    private const uint SimpUpdate = 0x8D840;
    private const uint MechMovement = 0x90;

    private const byte Triggers = 0x01;
    private const byte Simps = 0x0B;
    private const byte Counters = 0x16;
    private const byte Conditionals = 0x1F;
    private const byte TaskBoxes = 0x35;
    private const byte RaceTimers = 0x6D;
    private const byte Unsaved = 0x33;
    private const byte Buttons = 0x18;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly LiveField BaseFlags = new("Physical.BaseFlags", 0x6, 2, ValueKind.Flags);
    private static readonly LiveField EntityFlagsField = new("EntityFlags", Body, 1, ValueKind.Flags);
    private static readonly LiveField Target = new("TargetId", 0x14, 4, ValueKind.AssetId);
    private static readonly LiveField AttachId = new("AttachId", 0xC, 4, ValueKind.AssetId);
    private static readonly LiveField ModelId = new("Physical.ModelId", 0x48, 4, ValueKind.AssetId);

    private readonly Dictionary<uint, byte> recorded = [];

    private static LiveField MotionField(uint offset) => new("Motion", offset, 4, ValueKind.F32);

    private string? MechField(uint offset) => Evaluate("mech.field", MotionField(offset), (offset, Float)).Value;

    private void Word(uint address, uint value)
    {
        foreach ((int index, byte part) in BitConverter.GetBytes(value).Index()) recorded[address + (uint)index] = part;
    }

    /// <summary>A scene of these objects, in order, none of them updated.</summary>
    private void Scene(params (uint Id, byte Type, uint Flags)[] objects)
    {
        for (uint offset = 0; offset < 0x4F0; offset += 4) Word(SceneRecorded + offset, 0);
        Word(SceneRecorded + 0x6C, (uint)objects.Length);
        Word(SceneRecorded + 0x70, BasesRecorded);
        Word(SceneRecorded + 0x78, UpdatesRecorded);
        Word(SimpsRecorded, 0);

        foreach ((int index, (uint id, byte type, uint flags)) in objects.Index())
        {
            uint live = LiveRecorded + ((uint)index * LiveSize);
            Word(BasesRecorded + ((uint)index * 4), live);
            Word(live + 0x4, id);
            Word(live + 0x8, type | (flags << 16));
        }
    }

    private static PlacedBlock Block(int op, uint address, uint size, uint recordedAt, uint caller) =>
        new(0, op, address - 0xC, address, size, new AllocRequest(size, 16, recordedAt, caller));

    /// <summary>A field of an asset, where the landing writes these words of the asset.</summary>
    private ConditionValue Evaluate(string predicate, LiveField field, params (uint Offset, uint Value)[] writes)
    {
        PlacedBlock block = Block(0, Asset, 0x100, AssetRecorded, 0x123456);
        LandingRegion region = new(RegionKind.Block, block, field.Offset);
        LiveObjectNamerTests.AssetLayers layers = new(new() { [("TEST", OtherId)] = new AssetRef(OtherId, "other", typeof(CounterAsset)) });
        LandingMemory memory = new(
            new OriginalBytesReader(Platform, null),
            new RegionNamer(Platform, layers),
            [block, Block(1, 0xA00000, 0x4F0, SceneRecorded, Platform.Scene.SceneSite), Block(2, 0xA10000, 4, SimpsRecorded, SimpUpdatesSite)],
            [new LoadContext(new PresetCapture(recorded), ["TEST"])]);
        LandingWord[] landed = [.. writes.Select(write => new LandingWord(new FootprintWord(0, 4, write.Value), Asset + write.Offset, region, null, false, null))];
        FieldWrite[] written = [.. writes
            .Where(write => write.Offset <= field.Offset && field.End <= write.Offset + 4)
            .Select(write => new FieldWrite(new FootprintWord(0, 4, write.Value), field.Offset - write.Offset, 0, field.Size))];
        LandingField touched = new(Asset + field.Offset, field.Size, region, new LayerAssetName(new LayerId("TEST", 0), new AssetRef(AssetId, "asset", typeof(CounterAsset)), field.Offset, field), written);

        return PredicateSet.Library.Evaluate(predicate, new FieldContext(new Landing(new SphereAssignment(0, Asset), null, new LandingHeap(0, 0, 0), landed, [], memory), touched, new UnknownRegionTarget(0), Platform.Platform, "TEST"));
    }

    [Theory]
    [InlineData("flag.enabled", 0u, Float, "gained")]
    [InlineData("flag.enabled", Enabled, 0u, "lost")]
    [InlineData("flag.enabled", Enabled, Float, "same")]
    [InlineData("flag.persistent", Enabled, Float, "gained")]
    [InlineData("flag.persistent", Persistent, 0u, "lost")]
    [InlineData("flag.persistent", 0u, 0u, "same")]
    public void FlagChange_OfAnAssetsBaseFlags_ComparesTheBitBeforeAndAfter(string predicate, uint before, uint written, string expected)
    {
        Word(AssetRecorded + Header, before << 16);

        Assert.Equal(expected, Evaluate(predicate, BaseFlags, (Header, written)).Value);
    }

    [Theory]
    [InlineData(0x01u, "gained")]
    [InlineData(0x03u, "same")]
    public void FlagMoving_OfAnAssetsEntityFlags_ComparesTheBitBeforeAndAfter(uint before, string expected)
    {
        Word(AssetRecorded + Body, before);

        Assert.Equal(expected, Evaluate("flag.moving", EntityFlagsField, (Body, Float)).Value);
    }

    [Fact]
    public void FlagChange_BytesNothingHolds_HasNoOriginalBytes() =>
        Assert.Equal(Unavailable.NoOriginalBytes, Evaluate("flag.enabled", BaseFlags, (Header, Float)).Reason);

    [Theory]
    [InlineData(Simps, "2")]
    [InlineData(Counters, "25")]
    [InlineData(Unsaved, "0")]
    [InlineData(RaceTimers, "0")]
    [InlineData(Buttons, "unknown")]
    public void PersistenceWidth_IsWhatTheFlagDecidesForTheTypeBeforeTheLanding(byte type, string expected)
    {
        Word(AssetRecorded + Header, type);

        Assert.Equal(expected, Evaluate("persistence.width", BaseFlags, (Header, Float)).Value);
    }

    [Theory]
    [InlineData(TaskBoxes, Counters, "task-boxes")]
    [InlineData(RaceTimers, Counters, "race-timers")]
    [InlineData(RaceTimers, TaskBoxes, "both")]
    [InlineData(Counters, Simps, "other")]
    [InlineData(Unsaved, Unsaved, "none")]
    public void StreamDownstream_IsWhatIsSavedAfterTheObject(byte first, byte second, string expected)
    {
        Scene((AssetId, Simps, 0), (OtherId, first, Persistent), (OtherId + 1, second, Persistent));

        Assert.Equal(expected, Evaluate("stream.downstream", BaseFlags, (Header, Float)).Value);
    }

    [Fact]
    public void StreamDownstream_ObjectsBeforeItOrNotPersistent_DontCount()
    {
        Scene((OtherId, TaskBoxes, Persistent), (AssetId, Simps, Persistent), (OtherId + 1, RaceTimers, Enabled));

        Assert.Equal("none", Evaluate("stream.downstream", BaseFlags, (Header, Float)).Value);
    }

    [Fact]
    public void StreamDownstream_NoObjectOfTheAsset_HasNoOriginalBytes()
    {
        Scene((OtherId, TaskBoxes, Persistent));

        Assert.Equal(Unavailable.NoOriginalBytes, Evaluate("stream.downstream", BaseFlags, (Header, Float)).Reason);
    }

    [Theory]
    [InlineData(OtherId, "true")]
    [InlineData(Float, "false")]
    public void ValueNamesObject_IsWhetherAnAssetHasTheId(uint written, string expected) =>
        Assert.Equal(expected, Evaluate("value-names-object", Target, (Target.Offset, written)).Value);

    [Theory]
    [InlineData(Persistent, "true")]
    [InlineData(Enabled, "false")]
    public void AssetIsSaved_AnUntouchedHeader_IsItsPersistentFlag(uint flags, string expected)
    {
        Word(AssetRecorded + Header, flags << 16);

        Assert.Equal(expected, Evaluate("asset.is-saved", Target, (Target.Offset, 0)).Value);
    }

    [Theory]
    [InlineData(Enabled, Float, "true")]
    [InlineData(Persistent, 0u, "false")]
    public void AssetIsSaved_TheLandingWritesTheHeader_GoesByWhatItLeaves(uint flags, uint written, string expected)
    {
        Word(AssetRecorded + Header, flags << 16);

        Assert.Equal(expected, Evaluate("asset.is-saved", Target, (Header, written)).Value);
    }

    [Theory]
    [InlineData(0x2B73F0u, "true")]
    [InlineData(0x2B74A0u, "true")]
    [InlineData(0x2B7340u, "false")]
    [InlineData(0u, "false")]
    public void ConditionReadsObject_GoesByTheVariableTheConditionalWasBuiltWith(uint variable, string expected)
    {
        Scene((AssetId, Conditionals, Enabled));
        Word(LiveRecorded + 0x18, variable);

        Assert.Equal(expected, Evaluate("condition.reads-object", Target, (Target.Offset, 0)).Value);
    }

    [Theory]
    [InlineData(0xCDCDCD00u, "true")]
    [InlineData(0x00000001u, "false")]
    [InlineData(0x00000003u, "false")]
    public void TriggerIsBox_GoesByTheShapeTheTriggerWasBuiltWith(uint shape, string expected)
    {
        Scene((AssetId, Triggers, Enabled));
        Word(LiveRecorded + 0x1C, shape);

        Assert.Equal(expected, Evaluate("trigger.is-box", Target, (Target.Offset, 0)).Value);
    }

    [Fact]
    public void TriggerIsBox_ATriggerTheSceneLacks_HasNoOriginalBytes()
    {
        Scene((OtherId, Triggers, Enabled));

        Assert.Equal(Unavailable.NoOriginalBytes, Evaluate("trigger.is-box", Target, (Target.Offset, 0)).Reason);
    }

    [Theory]
    [InlineData(0x5u, "true")]
    [InlineData(0x3u, "false")]
    public void SoundIsAttached_FlagsTheLandingLeaves_GoesByTheirBit(uint flags, string expected)
    {
        Word(AssetRecorded + 0x1C, flags);

        Assert.Equal(expected, Evaluate("sound.is-attached", AttachId, (AttachId.Offset, Float)).Value);
    }

    [Fact]
    public void SoundIsAttached_FlagsTheLandingWrites_GoesByWhatItWrites()
    {
        Word(AssetRecorded + 0x1C, 0x4);

        Assert.Equal("false", Evaluate("sound.is-attached", AttachId, (AttachId.Offset, Float), (0x1C, Float)).Value);
    }

    [Theory]
    [InlineData(0x9Cu, 0u, "read")]
    [InlineData(0x9Cu, 1u, "unread")]
    [InlineData(0x9Cu, 4u, "read")]
    [InlineData(0x9Cu, 5u, "unread")]
    [InlineData(0x9Cu, 6u, "read")]
    [InlineData(0x9Cu, 7u, "unread")]
    [InlineData(0xACu, 0u, "unread")]
    [InlineData(0xACu, 1u, "read")]
    [InlineData(0xACu, 2u, "read")]
    [InlineData(0xACu, 6u, "unread")]
    [InlineData(0xACu, 255u, "read")]
    [InlineData(0x94u, 4u, "unread")]
    [InlineData(0x94u, 5u, "read")]
    [InlineData(0xC4u, 6u, "read")]
    public void MechField_OfAMovement_GoesByTheTypesThatRunItsStep(uint offset, uint movement, string expected)
    {
        Word(AssetRecorded + MechMovement, movement);

        Assert.Equal(expected, MechField(offset));
    }

    [Theory]
    [InlineData(0xB8u, 0u, "unread")]
    [InlineData(0xB8u, 1u, "read")]
    [InlineData(0xB8u, 3u, "read")]
    [InlineData(0xBCu, 0u, "read")]
    [InlineData(0xBCu, 1u, "read")]
    [InlineData(0xBCu, 2u, "unread")]
    public void MechField_OfADelay_GoesByTheLoopFlags(uint offset, uint loop, string expected)
    {
        Word(AssetRecorded + MechMovement, loop << 8);

        Assert.Equal(expected, MechField(offset));
    }

    [Fact]
    public void MechField_BeforeTheMotionAsset_IsNotAMechanisms() => Assert.Equal("not-a-mechanism", MechField(0x5C));

    [Fact]
    public void MechField_BytesNothingHolds_HasNoOriginalBytes() =>
        Assert.Equal(Unavailable.NoOriginalBytes, Evaluate("mech.field", MotionField(0x9C), (0x9C, Float)).Reason);

    [Theory]
    [InlineData(0xC48EEA37u, "carried")]
    [InlineData(0x3CBCBCD8u, "carried")]
    [InlineData(0x6E063A2Fu, "thrown")]
    [InlineData(0xB3384F91u, "thrown")]
    [InlineData(0xAC17EA7Au, "none")]
    [InlineData(0u, "none")]
    [InlineData(0x8D398D0Cu, "boxed")]
    [InlineData(0x0E9FFA48u, "gathered")]
    public void ModelSpecialCase_GoesByTheModelTheAssetNamed(uint model, string expected)
    {
        Word(AssetRecorded + ModelId.Offset, model);

        Assert.Equal(expected, Evaluate("model.special-case", ModelId, (ModelId.Offset, Float)).Value);
    }

    [Fact]
    public void ModelSpecialCase_BytesNothingHolds_HasNoOriginalBytes() =>
        Assert.Equal(Unavailable.NoOriginalBytes, Evaluate("model.special-case", ModelId, (ModelId.Offset, Float)).Reason);

    [Theory]
    [InlineData(LiveRecorded, 0u, "shared")]
    [InlineData(LiveRecorded, Suppressed, "none")]
    [InlineData(LiveRecorded + LiveSize, 0u, "none")]
    public void EntityUpdate_OfASimpsAsset_IsWhetherTheListHasItsObject(uint listed, uint flags, string expected)
    {
        Scene((AssetId, Simps, flags));
        Word(SimpsRecorded, listed);
        Word(LiveRecorded + 0x38, SimpUpdate);

        Assert.Equal(expected, Evaluate("entity.update", EntityFlagsField, (Body, Float)).Value);
    }

    [Theory]
    [InlineData("persistence.width")]
    [InlineData("flag.moving")]
    public void Evaluate_TheRenderPath_Throws(string predicate)
    {
        LandingMemory memory = new(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [], []);
        ConditionContext render = new(new Landing(new SphereAssignment(0, Asset), null, new LandingHeap(0, 0, 0), [], [], memory), Platform.Platform, "TEST");

        Assert.Throws<ArgumentException>(() => PredicateSet.Library.Evaluate(predicate, render));
    }
}
