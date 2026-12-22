using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BowlBuster.Tests.Classification;

public class LandingResultTests
{
    private const uint BlockAddress = 0x900000;
    private const uint Caller = 0x123456;
    private const string Float = CatalogNames.WrittenFloat;
    private const string Whole = CatalogNames.WriteWhole;

    private static readonly PlacedBlock Block = new(2, 17, BlockAddress - 0xC, BlockAddress, 0x1000, new AllocRequest(0x1000, 16, 0x500000, Caller));
    private static readonly LiveType Plat = PlatformProfile.XboxNtscU.Live.Find(0x06)!;
    private static readonly LiveField Id = Plat.Fields.Single(static field => field.Name == "id");
    private static readonly FieldOwner Lift = new("live", ["Base", "PLAT"], "LIFT", 3, 0x1234);
    private static readonly CatalogType PlatType = new("PLAT", ["Base", "PLAT"], new HashSet<string>());
    private static readonly FieldBytes Written = new([0x33, 0x33, 0x83, 0x40], null);
    private static readonly FieldBytes Original = new([0x34, 0x12, 0, 0], null) { Source = ByteSource.Capture };

    public static TheoryData<EngineVerdict> Verdicts => [.. Enum.GetValues<EngineVerdict>()];

    private static LandingField InBlock(uint offset, RegionName? name, RegionKind kind = RegionKind.Block, uint size = 4) =>
        new(BlockAddress + offset, size, new LandingRegion(kind, Block, offset), name, []);

    private static LandingField InObject(LiveField? field, uint offset) => InBlock(offset, new LiveObjectName(Plat, 3, 0x1234, null, offset, field));

    private static FieldClassification Classified(LandingField field, FieldTarget target) =>
        new(field, target, Float, Whole) { Value = Written, Original = Original };

    private static FieldClassification Classified(EngineVerdict verdict)
    {
        FieldClassification Named(FieldTarget target) => Classified(InObject(Id, Id.Offset), target);
        FieldClassification Memory(RegionKind kind) => Classified(InBlock(0x24, null, kind), new VerdictTarget(verdict));
        LookupEntryName slot = new(5, true, 0x1234, null);

        FieldClassification result = verdict switch
        {
            EngineVerdict.Unchanged or EngineVerdict.NoRule => Named(new RuleTarget(Lift, "id")),
            EngineVerdict.UnreadDiscriminator => Named(new UnreadDiscriminatorTarget(Lift, "id", "platform.type")),
            EngineVerdict.UnnamedField => Classified(InObject(null, 0x2B0), new UnnamedFieldTarget(Lift, 0x2B0)),
            EngineVerdict.Padding => Memory(RegionKind.Padding),
            EngineVerdict.Freed => Memory(RegionKind.Freed),
            EngineVerdict.AboveHeap => Memory(RegionKind.AboveHeap),
            EngineVerdict.Volatile => Classified(InBlock(0x40, new ModelMatrixName(null, 0, 1, 0)), new VerdictTarget(verdict)),
            EngineVerdict.UnknownRegion => Classified(InBlock(0x40, new UnknownRegionName(Caller)), new UnknownRegionTarget(Caller)),
            EngineVerdict.Lookup or EngineVerdict.EmptySlot => Classified(InBlock(0x2C, slot), new LookupTarget(slot)),
            _ => throw new ArgumentOutOfRangeException(nameof(verdict)),
        };
        return result with { Verdict = verdict };
    }

    private static LandingClassification Landing(params FieldClassification[] fields) => new(null!, new RenderClassification(), fields);

    private static string Json(LandingResult result) => JsonSerializer.Serialize(result, LandingResult.JsonOptions);

    private static JsonNode Field(FieldClassification field) => JsonNode.Parse(Json(LandingResult.Of(Landing(field))))!["fields"]![0]!;

    private static void AssertJson(string expected, JsonNode? actual) =>
        Assert.Equal(JsonNode.Parse(expected)?.ToJsonString(LandingResult.JsonOptions), actual?.ToJsonString(LandingResult.JsonOptions));

    private static FieldClassification ByRule()
    {
        CrashWindow window = new(CrashStage.Play, CrashStage.Leave);
        Outcome outcome = new("renamed");
        return Classified(InObject(Id, Id.Offset), new RuleTarget(Lift, "id")) with
        {
            Rule = new Rule("live.base.id", "live", PlatType, ["id"], [outcome]),
            Outcome = outcome,
            Effects = [new Effect("stream-shift", EffectTime.Reset), Effect.None],
            Unknown = new UnknownResult("suspected-crash", new OutcomeKey("live.base.id", "renamed"), window),
            Status = OutcomeStatus.Derived,
            Traced = true,
            Conditions = [new("write", ConditionValue.Of("whole")), new("flag.enabled", ConditionValue.Missing(Unavailable.NoPredicate))],
            Hypotheses = [new Hypothesis("idea", "live", PlatType, ["id"], "An idea.", [], HypothesisResult.Open)],
        };
    }

    [Fact]
    public void Serialize_AFieldARuleClassified_HoldsEveryPartOfTheResult()
    {
        JsonNode field = Field(ByRule());

        AssertJson(
            """
            {
              "field": {
                "region": "live", "type": "PLAT", "chain": ["Base", "PLAT"], "object": "LIFT", "element": 3, "id": "0x00001234",
                "name": "id", "offset": "0x4", "address": "0x00900004", "size": 4, "kind": "AssetId"
              },
              "block": { "kind": "live-object", "caller": "0x00123456", "position": 2, "op": 17 },
              "written": "4.1f", "write": "whole",
              "rule": "live.base.id", "outcome": "renamed",
              "effects": [{ "kind": "stream-shift", "at": "reset" }, { "kind": "none", "at": null }],
              "crash": null,
              "unknown": {
                "reason": "suspected-crash",
                "key": { "rule": "live.base.id", "outcome": "renamed" },
                "suspect": { "from": "play", "by": "leave" }
              },
              "status": "derived", "traced": true,
              "values": { "value": "0x40833333", "original": "0x00001234", "source": "capture" },
              "conditions": { "write": "whole", "flag.enabled": "no-predicate" },
              "hypotheses": ["idea"],
              "affected": []
            }
            """,
            field);
    }

    [Theory]
    [InlineData(EngineVerdict.Unchanged, "unchanged", "live", "id", "0x4", "live-object")]
    [InlineData(EngineVerdict.Padding, "padding", null, null, "0x24", "padding")]
    [InlineData(EngineVerdict.Freed, "freed", null, null, "0x24", "freed")]
    [InlineData(EngineVerdict.AboveHeap, "above-heap", null, null, "0x24", "above-heap")]
    [InlineData(EngineVerdict.Volatile, "volatile", null, null, "0x40", "model-instance")]
    [InlineData(EngineVerdict.UnknownRegion, "unknown-region", null, null, "0x40", "unknown")]
    [InlineData(EngineVerdict.UnnamedField, "unnamed-field", "live", "+0x2B0", "0x2B0", "live-object")]
    [InlineData(EngineVerdict.UnreadDiscriminator, "unread-discriminator", "live", "id", "0x4", "live-object")]
    [InlineData(EngineVerdict.NoRule, "no-rule", "live", "id", "0x4", "live-object")]
    [InlineData(EngineVerdict.Lookup, "lookup", "lookup", "entry", "0x4", "lookup-table")]
    [InlineData(EngineVerdict.EmptySlot, "empty-slot", "lookup", "entry", "0x4", "lookup-table")]
    public void Serialize_AnEngineVerdict_NamesTheOutcomeTheFieldAndTheBlock(
        EngineVerdict verdict, string outcome, string? region, string? name, string offset, string block)
    {
        JsonNode field = Field(Classified(verdict));

        Assert.Null(field["rule"]);
        Assert.Equal(outcome, (string?)field["outcome"]);
        Assert.Equal((region, name, offset), ((string?)field["field"]!["region"], (string?)field["field"]!["name"], (string?)field["field"]!["offset"]));
        Assert.Equal(block, (string?)field["block"]!["kind"]);
    }

    [Theory]
    [MemberData(nameof(Verdicts))]
    public void Deserialize_AnEngineVerdict_WritesTheSameJson(EngineVerdict verdict)
    {
        string json = Json(LandingResult.Of(Landing(Classified(verdict))));

        Assert.Equal(json, Json(JsonSerializer.Deserialize<LandingResult>(json, LandingResult.JsonOptions)!));
    }

    [Fact]
    public void Deserialize_AResult_ReadsBackItsParts()
    {
        FieldClassification lookup = Classified(EngineVerdict.Lookup) with { Affected = [ByRule()] };
        string json = Json(LandingResult.Of(Landing(ByRule(), lookup)));

        LandingResult read = JsonSerializer.Deserialize<LandingResult>(json, LandingResult.JsonOptions)!;

        Assert.Equal(json, Json(read));
        Assert.Equal(new UnknownResult("suspected-crash", new OutcomeKey("live.base.id", "renamed"), new CrashWindow(CrashStage.Play, CrashStage.Leave)), read.Fields[0].Unknown);
        Assert.Equal((ValueKind.AssetId, 0x900004u), (read.Fields[0].Field.Kind, read.Fields[0].Field.Address));
        Assert.Equal("renamed", Assert.Single(read.Fields[1].Affected).Outcome);
    }

    public static TheoryData<UnknownKey, string> Keys => new()
    {
        { new FieldKey("live", "PLAT", "+0x24"), """{ "region": "live", "type": "PLAT", "field": "+0x24" }""" },
        { new CallerKey(Caller), """{ "caller": "0x00123456" }""" },
        { new OutcomeKey("live.base.id", "renamed"), """{ "rule": "live.base.id", "outcome": "renamed" }""" },
        { new PredicateKey("flag.enabled", "xbox"), """{ "predicate": "flag.enabled", "platform": "xbox" }""" },
    };

    [Theory]
    [MemberData(nameof(Keys))]
    public void Serialize_AnUnknownsKey_HoldsOnlyItsOwnPropertiesAndReadsBack(UnknownKey key, string expected)
    {
        string json = JsonSerializer.Serialize(key, LandingResult.JsonOptions);

        AssertJson(expected, JsonNode.Parse(json));
        Assert.Equal(key, JsonSerializer.Deserialize<UnknownKey>(json, LandingResult.JsonOptions));
    }

    [Fact]
    public void Of_ARuleThatStopped_HasNoOutcome()
    {
        RulingResult result = LandingResult.Of(Landing(ByRule() with { Outcome = null })).Fields[0];

        Assert.Equal(("live.base.id", null), (result.Rule, result.Outcome));
    }

    [Fact]
    public void Of_AnAffectedObject_IsNamedByItsLookupFieldAtTheSlotsAddress()
    {
        FieldClassification slot = Classified(EngineVerdict.Lookup);
        FieldClassification lost = slot with { Target = new RuleTarget(Lift, CatalogNames.LookupUnfindable) };

        FieldResult result = LandingResult.Of(Landing(slot with { Affected = [lost] })).Fields[0].Affected.Single();

        Assert.Equal(("LIFT", CatalogNames.LookupUnfindable, null, slot.Field.Address), (result.Field.ObjectName, result.Field.Name, result.Field.Offset, result.Field.Address));
    }

    [Fact]
    public void Of_AnAssetsField_KeepsItsRealIndices()
    {
        LiveField link = new("Links[2].CheckAssetId", 0x50, 4, ValueKind.AssetId);
        LandingField field = InBlock(0x150, new LayerAssetName(new LayerId("TEST", 0), new AssetRef(0x1234, "COUNTER", typeof(object)), 0x50, link));

        FieldResult result = LandingResult.Of(Landing(Classified(field, new RuleTarget(Lift, "Links[].CheckAssetId")))).Fields[0];

        Assert.Equal(("Links[2].CheckAssetId", 0x50u, BlockKind.Layer), (result.Field.Name, result.Field.Offset, result.Block.Kind));
    }

    [Theory]
    [InlineData(false, 0u, ValueKind.AssetId)]
    [InlineData(true, 4u, ValueKind.Address)]
    public void Of_ALookupSlot_IsAnIdThenAPointer(bool isPointer, uint offset, ValueKind kind)
    {
        LookupEntryName slot = new(5, isPointer, null, null);

        FieldIdentity field = LandingResult.Of(Landing(Classified(InBlock(0x28 + offset, slot), new LookupTarget(slot)))).Fields[0].Field;

        Assert.Equal((5, offset, kind), (field.Element, field.Offset, field.Kind));
    }

    [Fact]
    public void Of_MemoryNoBlockEverHeld_HasOnlyItsKind()
    {
        LandingField field = new(BlockAddress, 4, new LandingRegion(RegionKind.AboveHeap, null, 0), null, []);

        FieldResult result = LandingResult.Of(Landing(Classified(field, new VerdictTarget(EngineVerdict.AboveHeap)))).Fields[0];

        Assert.Equal(new BlockIdentity(BlockKind.AboveHeap, null, null, null), result.Block);
    }

    [Theory]
    [InlineData(new byte[] { 0x33 }, "0x33")]
    [InlineData(new byte[] { 0x83, 0x40 }, "0x4083")]
    [InlineData(new byte[] { 0x33, 0x33, 0x83, 0x40, 0, 0, 0x80, 0x3F }, "0x40833333 0x3F800000")]
    [InlineData(new byte[] { 0x33, 0x33, 0x83, 0x40, 0x33, 0x12 }, "0x40833333 0x1233")]
    public void Of_KnownBytes_AreLittleEndianWords(byte[] bytes, string expected)
    {
        FieldClassification field = Classified(EngineVerdict.NoRule) with { Value = new FieldBytes(bytes, null) };

        Assert.Equal(expected, LandingResult.Of(Landing(field)).Fields[0].Values.Value);
    }

    [Theory]
    [InlineData(Unavailable.NoOriginalBytes, "no-original-bytes")]
    [InlineData(Unavailable.VolatileOriginal, "volatile-original")]
    public void Of_UnknownBytes_AreTheirReason(Unavailable reason, string expected)
    {
        FieldClassification field = Classified(EngineVerdict.NoRule) with { Original = FieldBytes.Missing(reason) };

        Assert.Equal(new FieldValues("0x40833333", expected, null), LandingResult.Of(Landing(field)).Fields[0].Values);
    }

    [Theory]
    [InlineData("\"900000\"")]
    [InlineData("\"0x\"")]
    [InlineData("\"0x123456789\"")]
    [InlineData("9437184")]
    public void Deserialize_AnAddressThatIsntA32BitHexString_ThrowsJsonException(string address) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CallerKey>($$"""{ "caller": {{address}} }""", LandingResult.JsonOptions));

    [Fact]
    public void Deserialize_AKeyOfNoKnownShape_ThrowsJsonException() =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UnknownKey>("""{ "block": 1 }""", LandingResult.JsonOptions));
}
