using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;
using EvilHop.Assets;

namespace BowlBuster.Tests.Classification;

public class FieldTargetsTests
{
    private const uint Simulated = 0x900000;
    private const uint Recorded = 0x500000;
    private const uint Caller = 0x123456;
    private const byte Mechanism = (byte)PlatformType.Mechanism;
    private const string Subtypes = """
        live:
          PLAT: { by: platform.type, values: PlatformType }
          PLAT/Mechanism: { by: motion.kind }
        """;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly LiveType Plat = Platform.Live.Find(0x06)!;
    private static readonly LiveField PlatformTypeField = Plat.Fields.Single(static field => field.Name == "platform.type");
    private static readonly LiveField MotionKind = Plat.Fields.Single(static field => field.Name == "motion.kind");
    private static readonly LiveField BaseFlags = Plat.Fields.Single(static field => field.Name == "baseFlags");
    private static readonly PlacedBlock Objects = Block(Simulated, 2 * Plat.Size);
    private static readonly CatalogNames Names = new CatalogNames(Platform).WithSubtypes(new StringReader(Subtypes));
    private static readonly Vocabulary Vocabulary = ReadVocabulary();

    private static Vocabulary ReadVocabulary()
    {
        using StreamReader reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Catalog", "Catalogs", "valid", "vocabulary.yaml"));
        return Vocabulary.Read(reader);
    }

    private static PlacedBlock Block(uint address, uint size, uint caller = Caller) =>
        new(0, 0, address - 0xC, address, size, new AllocRequest(size, 16, Recorded + (address - Simulated), caller));

    private static RuleCatalog Catalog(string rules = "", string hypothesis = "") => RuleCatalog.Create(
        Vocabulary,
        Names,
        rules is "" ? [] : Rule.ReadFile(new StringReader(rules), Names, Vocabulary, "rules.yaml"),
        hypothesis is "" ? [] : [Hypothesis.ReadFile(new StringReader(hypothesis), Names, "idea.yaml")]);

    private static LandingMemory Memory(Dictionary<uint, byte> recorded, params PlacedBlock[] live) =>
        new(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), live, [new LoadContext(new PresetCapture(recorded), [])]);

    private static Dictionary<uint, byte> Discriminators(byte type, byte? motion = null) => motion is { } kind
        ? new() { [Recorded + PlatformTypeField.Offset] = type, [Recorded + MotionKind.Offset] = kind }
        : new() { [Recorded + PlatformTypeField.Offset] = type };

    private static LandingField InObject(LiveField? field, uint offset, uint size = 4) => new(
        Simulated + offset, field?.Size ?? size, new LandingRegion(RegionKind.Block, Objects, offset), new LiveObjectName(Plat, 0, 0x1234, null, offset, field), []);

    private static LandingField Named(RegionName name, PlacedBlock? block = null, uint offset = 0) =>
        new((block ?? Objects).Address + offset, 4, new LandingRegion(RegionKind.Block, block ?? Objects, offset), name, []);

    private static FieldTarget Target(LandingField field, Dictionary<uint, byte>? recorded = null, RuleCatalog? catalog = null) =>
        FieldTargets.Of(field, Memory(recorded ?? [], Objects), catalog ?? Catalog());

    private static string BaseFlagsRule(string type) => $$"""
        region: live
        type: {{type}}
        rules:
          - id: live.flags
            fields: [baseFlags]
            outcomes:
              - { id: any, unknown: untraced-reader, report: r }
        """;

    [Theory]
    [InlineData(RegionKind.Padding, EngineVerdict.Padding)]
    [InlineData(RegionKind.Freed, EngineVerdict.Freed)]
    [InlineData(RegionKind.AboveHeap, EngineVerdict.AboveHeap)]
    public void Of_MemoryOutsideABlock_IsTheEnginesVerdict(RegionKind kind, EngineVerdict verdict)
    {
        LandingField field = new(Simulated - 4, 4, new LandingRegion(kind, Objects, 4), null, []);

        Assert.Equal(new VerdictTarget(verdict), Target(field));
    }

    [Fact]
    public void Of_AHeader_IsAnUnknownRegionByTheBlocksCaller()
    {
        LandingField field = new(Simulated - 8, 4, new LandingRegion(RegionKind.Header, Objects, 4), null, []);

        Assert.Equal(new UnknownRegionTarget(Caller), Target(field));
    }

    [Fact]
    public void Of_ABlockNoNamerNames_IsAnUnknownRegionByItsCaller() =>
        Assert.Equal(new UnknownRegionTarget(0xABCDEF), Target(Named(new UnknownRegionName(0xABCDEF))));

    [Fact]
    public void Of_AModelPoolsMatrices_AreVolatile()
    {
        PlacedBlock pool = Block(Simulated + 0x10000, 72_588, Platform.Sites.ModelPool);
        LandingField field = Named(new UnknownRegionName(0), pool, 0x10);

        Assert.Equal(new VerdictTarget(EngineVerdict.Volatile), FieldTargets.Of(field, Memory([], pool), Catalog()));
    }

    [Fact]
    public void Of_ALayersPadding_IsPadding()
    {
        AssetRef asset = new(1, "first", typeof(CounterAsset));

        Assert.Equal(new VerdictTarget(EngineVerdict.Padding), Target(Named(new LayerPaddingName(new LayerId("TARG", 0), asset, asset, 1))));
    }

    [Fact]
    public void Of_ALiveObjectsField_RunsItsChainThroughEveryDiscriminator()
    {
        RuleTarget target = Assert.IsType<RuleTarget>(Target(InObject(BaseFlags, BaseFlags.Offset), Discriminators(Mechanism, 2)));

        Assert.Equal(["Base", "Entity", "PLAT", "PLAT/Mechanism", "PLAT/Mechanism/0x02"], target.Owner.Chain);
        Assert.Equal(("live", "baseFlags", 0, (uint?)0x1234), (target.Owner.Region, target.Field, target.Owner.Element, target.Owner.Id));
    }

    [Fact]
    public void Of_ADiscriminatorValueItsEnumDoesntName_IsANumber()
    {
        RuleTarget target = Assert.IsType<RuleTarget>(Target(InObject(BaseFlags, BaseFlags.Offset), Discriminators(0x33)));

        Assert.Equal("PLAT/0x33", target.Owner.Type);
    }

    [Fact]
    public void Of_AnUnreadDiscriminatorNoSubtypeClaims_StopsTheChainAtTheType()
    {
        RuleTarget target = Assert.IsType<RuleTarget>(Target(InObject(BaseFlags, BaseFlags.Offset), catalog: Catalog(BaseFlagsRule("PLAT"))));

        Assert.Equal("PLAT", target.Owner.Type);
    }

    [Fact]
    public void Of_AnUnreadDiscriminatorASubtypesRuleClaims_IsUnread()
    {
        FieldTarget target = Target(InObject(BaseFlags, BaseFlags.Offset), catalog: Catalog(BaseFlagsRule("PLAT/Pendulum")));

        UnreadDiscriminatorTarget unread = Assert.IsType<UnreadDiscriminatorTarget>(target);
        Assert.Equal(("PLAT", "baseFlags", "platform.type"), (unread.Owner.Type, unread.Field, unread.Discriminator));
    }

    [Fact]
    public void Of_AnUnreadSecondDiscriminatorASubtypesHypothesisClaims_IsUnread()
    {
        const string hypothesis = """
            id: idea
            match: { region: live, type: PLAT/Mechanism/0x02, fields: [baseFlags] }
            idea: An idea.
            basis: [an invented section]
            result: open
            """;

        FieldTarget target = Target(InObject(BaseFlags, BaseFlags.Offset), Discriminators(Mechanism), Catalog(hypothesis: hypothesis));

        UnreadDiscriminatorTarget unread = Assert.IsType<UnreadDiscriminatorTarget>(target);
        Assert.Equal(("PLAT/Mechanism", "motion.kind"), (unread.Owner.Type, unread.Discriminator));
    }

    [Fact]
    public void Of_BytesALiveLayoutDoesntName_AreAnUnnamedFieldAtTheirOffset()
    {
        UnnamedFieldTarget target = Assert.IsType<UnnamedFieldTarget>(Target(InObject(null, 0x2B0), Discriminators(Mechanism, 2)));

        Assert.Equal(("PLAT/Mechanism/0x02", 0x2B0u), (target.Owner.Type, target.Offset));
    }

    [Fact]
    public void Of_AnAssetsField_IsItsClassChainAndIndexlessPath()
    {
        LayerAssetName name = new(new LayerId("TARG", 0), new AssetRef(7, "a counter", typeof(CounterAsset)), 0x20, new LiveField("Links[2].Param[0]", 0x20, 4, ValueKind.F32));

        RuleTarget target = Assert.IsType<RuleTarget>(Target(Named(name)));

        Assert.Equal(["BaseAsset", "CounterAsset"], target.Owner.Chain);
        Assert.Equal(("asset", "Links[].Param[]", "a counter", (uint?)7), (target.Owner.Region, target.Field, target.Owner.ObjectName, target.Owner.Id));
    }

    [Fact]
    public void Of_APointerEntry_IsTheArraysEntry()
    {
        RuleTarget target = Assert.IsType<RuleTarget>(Target(Named(new PointerEntryName("items", 3, null))));

        Assert.Equal(("pointer-array", "items", "entry", (int?)3), (target.Owner.Region, target.Owner.Type, target.Field, target.Owner.Element));
        Assert.Equal([CatalogNames.AnyArray, "items"], target.Owner.Chain);
    }

    [Fact]
    public void Of_AnEntryOfAnOwnedArray_IsItsOwners()
    {
        LiveObjectName group = new(Platform.Live.Types.First(static type => type.Name == "GRUP"), 0, 7, new AssetRef(7, "a group", typeof(GroupAsset)), 0, null);

        RuleTarget target = Assert.IsType<RuleTarget>(Target(Named(new PointerEntryName("items", 3, null, group))));

        Assert.Equal("a group", target.Owner.ObjectName);
    }

    [Fact]
    public void Of_ARecord_IsItsArraysField()
    {
        LiveField velocity = new("velocity", 0x10, 0xC, ValueKind.Vector3);

        RuleTarget target = Assert.IsType<RuleTarget>(Target(Named(new RecordArrayName("particles", 5, 0x10, velocity))));

        Assert.Equal(("record", "particles", "velocity", (int?)5), (target.Owner.Region, target.Owner.Type, target.Field, target.Owner.Element));
    }

    [Fact]
    public void Of_TheScenesUnnamedBytes_AreAnUnnamedField()
    {
        UnnamedFieldTarget target = Assert.IsType<UnnamedFieldTarget>(Target(Named(new SceneName(0x2, null))));

        Assert.Equal(("scene", 0x2u), (target.Owner.Type, target.Offset));
    }

    [Fact]
    public void Of_TheEnv_IsAnUnnamedField() =>
        Assert.Equal(0x24u, Assert.IsType<UnnamedFieldTarget>(Target(Named(new EnvName(0x24)))).Offset);

    [Fact]
    public void Of_ALookupEntry_IsLeftToTheLookupTable()
    {
        LookupEntryName entry = new(4, true, null, null);

        Assert.Equal(new LookupTarget(entry), Target(Named(entry)));
    }
}
