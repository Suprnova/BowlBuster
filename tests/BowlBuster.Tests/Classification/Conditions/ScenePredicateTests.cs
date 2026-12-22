using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;
using EvilHop.Common;

namespace BowlBuster.Tests.Classification.Conditions;

public class ScenePredicateTests
{
    private const uint Object = 0x900000;
    private const uint ObjectRecorded = 0x500000;
    private const uint SenderRecorded = 0x500400;
    private const uint SceneRecorded = 0x600000;
    private const uint SimpsRecorded = 0x601000;
    private const uint BasesRecorded = 0x602000;
    private const uint UpdatesRecorded = 0x603000;
    private const uint AssetRecorded = 0x700000;
    private const uint LinksRecorded = 0x700800;
    private const uint SimpUpdatesSite = 0x99932;

    private const uint ObjectId = 0x1234;
    private const uint Enabled = 0x1;
    private const uint Persistent = 0x2;
    private const uint Suppressed = 0x40;

    private const byte Triggers = 0x01;
    private const byte Platforms = 0x06;
    private const byte Simps = 0x0B;
    private const byte Groups = 0x11;
    private const byte Counters = 0x16;
    private const byte Scripts = 0x2A;
    private const byte RingControllers = 0x71;

    private const uint PlatformUpdate = 0x6DEF0;
    private const uint SimpUpdate = 0x8D840;
    private const uint TriggerUpdate = 0x8E880;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;

    private readonly Dictionary<uint, byte> recorded = [];

    /// <summary>A scene of the object and a sender, neither updated.</summary>
    public ScenePredicateTests()
    {
        for (uint offset = 0; offset < 0x4F0; offset += 4) Word(SceneRecorded + offset, 0);
        for (uint offset = 0; offset < 0x800; offset += 4) Word(ObjectRecorded + offset, 0);
        for (uint offset = 0; offset < 0x1000; offset += 4) Word(AssetRecorded + offset, 0);

        Word(SceneRecorded + 0x6C, 2);
        Word(SceneRecorded + 0x70, BasesRecorded);
        Word(SceneRecorded + 0x78, UpdatesRecorded);
        Word(BasesRecorded, ObjectRecorded);
        Word(BasesRecorded + 4, SenderRecorded);
        Word(UpdatesRecorded, ObjectRecorded);
        Word(SimpsRecorded, SenderRecorded);
    }

    private void Word(uint address, uint value)
    {
        foreach ((int index, byte part) in BitConverter.GetBytes(value).Index()) recorded[address + (uint)index] = part;
    }

    private void Live(uint address, byte type, uint flags, uint links = 0)
    {
        Word(address + 0x8, type | (links << 8) | (flags << 16));
        Word(address + 0xC, links is 0 ? 0 : LinksRecorded);
        Word(address + 0x14, AssetRecorded);
    }

    private static PlacedBlock Block(int op, uint address, uint size, uint recordedAt, uint caller) =>
        new(0, op, address - 0xC, address, size, new AllocRequest(size, 16, recordedAt, caller));

    private ConditionValue Evaluate(string predicate, byte type = Counters, uint id = ObjectId)
    {
        LiveType live = Platform.Live.Find(type)!;
        PlacedBlock block = Block(0, Object, 0x1000, ObjectRecorded, 0x123456);
        LandingMemory memory = new(
            new OriginalBytesReader(Platform, null),
            new RegionNamer(Platform, null),
            [block, Block(1, 0xA00000, 0x4F0, SceneRecorded, Platform.Scene.SceneSite), Block(2, 0xA10000, 4, SimpsRecorded, SimpUpdatesSite)],
            [new LoadContext(new PresetCapture(recorded), [])]);
        LandingField field = new(Object, 4, new LandingRegion(RegionKind.Block, block, 0), new LiveObjectName(live, 0, id, null, 0, live.Fields[0]), []);
        Landing landing = new(new SphereAssignment(0, Object), null, new LandingHeap(0, 0, 0), [], [], memory);

        return PredicateSet.Library.Evaluate(predicate, new FieldContext(landing, field, new RuleTarget(new FieldOwner("live", live.Chain, null, 0, id), "vtable"), Platform.Platform, "TEST"));
    }

    [Theory]
    [InlineData(Platforms, Enabled, PlatformUpdate, "shared")]
    [InlineData(Triggers, Enabled, TriggerUpdate, "own")]
    [InlineData(Platforms, 0u, PlatformUpdate, "none")]
    [InlineData(Platforms, Enabled | Suppressed, PlatformUpdate, "none")]
    public void EntityUpdate_InTheUpdateArray_GoesByItsFlagsAndItsFunction(byte type, uint flags, uint update, string expected)
    {
        Word(SceneRecorded + 0x74, 1);
        Live(ObjectRecorded, type, flags);
        Word(ObjectRecorded + 0x38, update);

        Assert.Equal(expected, Evaluate("entity.update", type).Value);
    }

    [Theory]
    [InlineData(ObjectRecorded, 0u, "shared")]
    [InlineData(ObjectRecorded, Suppressed, "none")]
    [InlineData(SenderRecorded, Enabled, "none")]
    public void EntityUpdate_ASimp_IsWhetherTheListHasItEnabledOrNot(uint listed, uint flags, string expected)
    {
        Word(SimpsRecorded, listed);
        Live(ObjectRecorded, Simps, flags);
        Word(ObjectRecorded + 0x38, SimpUpdate);

        Assert.Equal(expected, Evaluate("entity.update", Simps).Value);
    }

    [Theory]
    [InlineData(62u, "other")]
    [InlineData(63u, "pad")]
    [InlineData(76u, "pad")]
    [InlineData(77u, "other")]
    [InlineData(87u, "scene-begin")]
    [InlineData(132u, "game-state-play")]
    public void ObjectEvents_ALinkToTheObject_IsTheEventItFiresOn(uint fires, string expected)
    {
        Live(SenderRecorded, Counters, Enabled | Persistent, links: 1);
        Word(LinksRecorded, fires | (4 << 16));
        Word(LinksRecorded + 4, ObjectId);

        Assert.Equal(expected, Evaluate("object.events").Value);
    }

    [Theory]
    [InlineData(Counters, Enabled, 0u, 0u, "other")]
    [InlineData(Counters, 0u, Enabled, 0u, "scene-begin")]
    [InlineData(Counters, Persistent, Enabled, 0u, "other")]
    [InlineData(Counters, Enabled | Persistent, 0u, 0u, "scene-begin")]
    [InlineData(Counters, Enabled, Enabled, 0x99u, "other")]
    [InlineData(Groups, Enabled, Enabled, 0u, "other")]
    public void ObjectEvents_ASceneBeginLink_CountsAsOneOnlyIfAResetFiresIt(byte type, uint flags, uint assetFlags, uint check, string expected)
    {
        Live(SenderRecorded, type, flags, links: 1);
        Word(AssetRecorded + 0x4, assetFlags << 16);
        Word(LinksRecorded, 87);
        Word(LinksRecorded + 4, ObjectId);
        Word(LinksRecorded + 0x1C, check);

        Assert.Equal(expected, Evaluate("object.events").Value);
    }

    [Fact]
    public void ObjectEvents_SeveralLinks_IsTheSurest()
    {
        Live(SenderRecorded, Counters, Enabled | Persistent, links: 3);
        for (uint index = 0; index < 3; index++) Word(LinksRecorded + (index * 0x20) + 4, ObjectId);
        Word(LinksRecorded, 20);
        Word(LinksRecorded + 0x20, 87);
        Word(LinksRecorded + 0x40, 63);

        Assert.Equal("scene-begin", Evaluate("object.events").Value);
    }

    [Fact]
    public void ObjectEvents_AnObjectWithoutLinksWhoseAssetIsOutsideTheCapture_IsStillRead()
    {
        Live(SenderRecorded, Counters, Enabled);
        Word(SenderRecorded + 0x14, 0x10);

        Assert.Equal("none", Evaluate("object.events").Value);
    }

    [Theory]
    [InlineData(ObjectId, "other")]
    [InlineData(0x5678u, "none")]
    public void ObjectEvents_AScript_CountsTheObjectsItsEventsName(uint target, string expected)
    {
        Live(SenderRecorded, Scripts, Enabled);
        Word(AssetRecorded + 0xC, 2);
        Word(AssetRecorded + 0x14 + 0x20 + 4, target);

        Assert.Equal(expected, Evaluate("object.events").Value);
    }

    [Theory]
    [InlineData(ObjectId, "true")]
    [InlineData(0x5678u, "false")]
    public void RingControlled_IsWhetherTheControllersAssetListsTheObject(uint listed, string expected)
    {
        Live(SenderRecorded, RingControllers, Enabled);
        Word(AssetRecorded + 0x1C, 2);
        Word(AssetRecorded + 0x38 + 4, listed);

        Assert.Equal(expected, Evaluate("ring.controlled").Value);
    }

    [Theory]
    [InlineData("ENEMY_MANLINESS_POINT01", "true")]
    [InlineData("ENEMY_MANLINESS_POINT100", "true")]
    [InlineData("ENEMY_MANLINESS_POINT00", "false")]
    [InlineData("ENEMY_MANLINESS_POINT101", "false")]
    public void FoundByName_IsOneOfTheHundredNames(string name, string expected) =>
        Assert.Equal(expected, Evaluate("reset.finds-by-name", id: AssetId.FromName(name).Value).Value);

    [Fact]
    public void ObjectEvents_AnObjectOnlyPassedAlong_IsAParameter()
    {
        Live(SenderRecorded, Counters, Enabled, links: 1);
        Word(LinksRecorded + 0x18, ObjectId);

        Assert.Equal("parameter", Evaluate("object.events").Value);
    }

    [Fact]
    public void ObjectEvents_AnObjectAScriptOnlyPassesAlong_IsAParameter()
    {
        Live(SenderRecorded, Scripts, Enabled);
        Word(AssetRecorded + 0xC, 1);
        Word(AssetRecorded + 0x14 + 0x1C, ObjectId);

        Assert.Equal("parameter", Evaluate("object.events").Value);
    }

    [Theory]
    [InlineData(1u, "task-counter")]
    [InlineData(0u, "none")]
    public void RoleInMenu_ACounter_IsWhetherAGroupNoLinkReachesHoldsIt(uint items, string expected)
    {
        Live(ObjectRecorded, Counters, Enabled);
        Word(ObjectRecorded + 0x4, ObjectId);
        Live(SenderRecorded, Groups, Enabled);
        Word(SenderRecorded + 0x18, UpdatesRecorded);
        Word(AssetRecorded + 0x8, items);

        Assert.Equal(expected, Evaluate("menu.role").Value);
    }

    [Theory]
    [InlineData("entity.update")]
    [InlineData("menu.role")]
    [InlineData("object.events")]
    [InlineData("ring.controlled")]
    public void Evaluate_ASceneTheCaptureDoesntHold_HasNoOriginalBytes(string predicate)
    {
        Live(ObjectRecorded, Platforms, Enabled);
        Word(SceneRecorded + 0x6C, 3);
        Word(SceneRecorded + 0x74, 2);

        Assert.Equal(Unavailable.NoOriginalBytes, Evaluate(predicate, Platforms).Reason);
    }

    [Fact]
    public void Evaluate_AFieldOfNoObject_Throws()
    {
        Landing landing = new(new SphereAssignment(0, Object), null, new LandingHeap(0, 0, 0), [], [], new LandingMemory(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [], []));

        Assert.Throws<ArgumentException>(() => PredicateSet.Library.Evaluate("object.events", new ConditionContext(landing, Platform.Platform, "TEST")));
    }
}
