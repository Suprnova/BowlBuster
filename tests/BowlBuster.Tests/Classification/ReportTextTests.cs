using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Classification;

public class ReportTextTests
{
    private static readonly byte[] Float = TextFixture.Bytes(0x40833333);
    private static readonly byte[] Before = TextFixture.Bytes(TextFixture.CrateId);
    private static readonly CatalogType Type = new("PLAT", ["Base", "PLAT"], new HashSet<string>());
    private static readonly ReportText Text = new(TextFixture.Profile, TextFixture.Landing(), Detail.Brief);

    private static T ByRule<T>(T ruling, string report, string? explanation = null, params KeyValuePair<string, ConditionValue>[] conditions)
        where T : Ruling
    {
        Outcome outcome = new("outcome") { Report = report, Explanation = explanation };
        return (T)((Ruling)ruling with { Rule = new Rule("live.test", "live", Type, ["id"], [outcome]), Outcome = outcome, Conditions = conditions });
    }

    private static FieldClassification Slot(params FieldClassification[] affected)
    {
        LookupEntryName slot = new(5, true, 0x9ABC, null);
        return TextFixture.Classified(TextFixture.Field(slot), new LookupTarget(slot), Float, Before) with { Verdict = EngineVerdict.Lookup, Affected = affected };
    }

    private static FieldClassification Lost(string field) => Slot() with { Target = new RuleTarget(TextFixture.Lift, field) };

    [Theory]
    [InlineData("{object} stops", "LIFT stops")]
    [InlineData("the {field} changes", "The id changes")]
    [InlineData("it becomes {value}", "It becomes 0x40833333 (no asset)")]
    [InlineData("it was {original}", "It was CRATE")]
    [InlineData("it lies in {block}", "It lies in LIFT (PLAT/Mechanism)")]
    [InlineData("its flag is {flag.enabled}", "Its flag is lost")]
    [InlineData("its role is {menu.role}", "Its role is unknown")]
    [InlineData("its motion is {mech.motion}", "Its motion is unknown")]
    [InlineData("{object}'s {field}: {original} to {value}, {object}", "LIFT's id: CRATE to 0x40833333 (no asset), LIFT")]
    public void Report_AnOutcome_FillsItsPlaceholders(string report, string expected)
    {
        FieldClassification field = ByRule(
            TextFixture.OnLift("id", Float, Before), report, null,
            new("flag.enabled", ConditionValue.Of("lost")), new("menu.role", ConditionValue.Missing(Unavailable.NoPredicate)));

        Assert.Equal(expected, Text.Report(field));
    }

    [Fact]
    public void Report_AnAssetsField_KeepsItsRealIndices()
    {
        LiveField link = new("Links[2].CheckAssetId", 0x50, 4, ValueKind.AssetId);
        LandingField field = TextFixture.Field(new LayerAssetName(new("TEST", 0), TextFixture.Crate, 0x50, link));
        FieldOwner owner = new("asset", ["CounterAsset"], "CRATE", null, TextFixture.CrateId);

        Assert.Equal("CRATE's Links[2].CheckAssetId", Text.Report(ByRule(TextFixture.Classified(field, new RuleTarget(owner, "Links[].CheckAssetId")), "{object}'s {field}")));
    }

    [Theory]
    [InlineData(TextFixture.OtherAddress, "It lies in a block allocated from 0x123456, of memory outside this load's live blocks")]
    [InlineData(0xA00000u, "It lies in unknown, of unknown")]
    public void Report_TheRenderPath_NamesTheBlockItsFlagsLieIn(uint sphere, string expected)
    {
        ReportText text = new(TextFixture.Profile, TextFixture.Landing(sphere), Detail.Brief);

        Assert.Equal(expected, text.Report(ByRule(new RenderClassification(), "it lies in {block}, of {target}")));
    }

    [Theory]
    [InlineData(TextFixture.OtherRecorded, "a block allocated from 0x123456")]
    [InlineData(0x2AF604u, "the executable's data")]
    [InlineData(0x40833333u, "memory outside this load's live blocks")]
    public void Report_TheRendersTarget_IsWhereItsSphereGoes(uint data, string expected)
    {
        PlacedBlock block = new(0, 0, TextFixture.OtherAddress - 0xC, TextFixture.OtherAddress, 0x1000, new AllocRequest(0x1000, 16, TextFixture.OtherRecorded, TextFixture.OtherCaller));
        Dictionary<uint, byte> recorded = BitConverter.GetBytes(data).Index().ToDictionary(static pair => TextFixture.OtherRecorded + 0x10 + (uint)pair.Index, static pair => pair.Item);
        LandingMemory memory = new(new OriginalBytesReader(TextFixture.Profile, null), new RegionNamer(TextFixture.Profile, null), [block], [new LoadContext(new PresetCapture(recorded), [])]);
        ReportText text = new(TextFixture.Profile, TextFixture.Landing(TextFixture.OtherAddress) with { Memory = memory }, Detail.Brief);

        Assert.Equal($"It writes into {expected}", text.Report(ByRule(new RenderClassification(), "it writes into {target}")));
    }

    [Fact]
    public void Explanation_IsFilledOrNull()
    {
        FieldClassification field = TextFixture.OnLift("id", Float, Before);

        Assert.Equal("The lift, LIFT, stops.", Text.Explanation(ByRule(field, "stops", "the lift, {object}, stops.\n")));
        Assert.Null(Text.Explanation(ByRule(field, "stops")));
        Assert.Null(Text.Explanation(field));
    }

    [Theory]
    [InlineData(Unavailable.NoPredicate, "Whether this changes anything depends on flag.enabled, which isn't implemented for xbox yet")]
    [InlineData(Unavailable.NoOriginalBytes, "Whether this changes anything depends on flag.enabled, which needs original bytes nothing holds")]
    [InlineData(Unavailable.VolatileOriginal, "Whether this changes anything depends on flag.enabled, which needs bytes the game rebuilds every frame")]
    public void Report_ARuleThatStopped_NamesTheConditionItStoppedAt(Unavailable reason, string expected)
    {
        FieldClassification field = ByRule(
            TextFixture.OnLift("id"), "", null,
            new("write", ConditionValue.Of("whole")), new("flag.enabled", ConditionValue.Missing(reason))) with
        { Outcome = null };

        Assert.Equal(expected, Text.Report(field));
    }

    [Theory]
    [InlineData(EngineVerdict.Unchanged, "already held CRATE: no effect")]
    [InlineData(EngineVerdict.Padding, "nothing reads it")]
    [InlineData(EngineVerdict.Freed, "nothing has reused it")]
    [InlineData(EngineVerdict.AboveHeap, "memory no live object uses")]
    [InlineData(EngineVerdict.Volatile, "rebuilt every frame, so what it held can't be known")]
    [InlineData(EngineVerdict.UnknownRegion, "what this memory is isn't known")]
    [InlineData(EngineVerdict.EmptySlot, "the slot was empty, so lookups continue past it as before")]
    [InlineData(EngineVerdict.UnnamedField, "What this part of LIFT holds isn't known")]
    public void Report_AnEngineVerdict_SaysWhatItMeans(EngineVerdict verdict, string expected) =>
        Assert.Equal(expected, Text.Report(TextFixture.OnLift("id", Before, Before) with { Verdict = verdict }));

    [Fact]
    public void Report_NoRule_NamesTheFieldARuleWouldClaim()
    {
        static UnknownResult Unknown(string type, string field) => new("no-rule", new FieldKey("live", type, field));

        Assert.Equal("No rule covers PLAT.id yet", Text.Report(TextFixture.OnLift("id") with { Verdict = EngineVerdict.NoRule, Unknown = Unknown("PLAT", "id") }));
        Assert.Equal("No rule covers the render path yet", Text.Report(new RenderClassification { Verdict = EngineVerdict.NoRule, Unknown = Unknown("render", "") }));
    }

    [Fact]
    public void Report_AnUnreadDiscriminator_NamesIt()
    {
        FieldOwner plat = TextFixture.Lift with { Chain = ["Base", "Entity", "PLAT"] };
        FieldClassification field = TextFixture.OnLift("id") with { Target = new UnreadDiscriminatorTarget(plat, "id", "platform.type"), Verdict = EngineVerdict.UnreadDiscriminator };

        Assert.Equal("Which kind of PLAT LIFT is isn't known: its platform.type has no original bytes", Text.Report(field));
    }

    public static TheoryData<int, string> Lookups => new()
    {
        { 0, "Which object this slot held isn't known" },
        { 1, "The same landing overwrites the slot's ID, so no lookup reaches this pointer" },
        { 2, "LIFT can no longer be found" },
        { 3, "Looking up LIFT gives an invalid pointer" },
        { 4, "Looking up the object this slot held no longer works, and which object that is isn't known" },
        { 5, "The zero ends the probe here: 2 objects can no longer be found" },
    };

    [Theory]
    [MemberData(nameof(Lookups))]
    public void Report_ALookupSlot_SaysWhatItsObjectsLose(int index, string expected)
    {
        FieldClassification lost = Lost(CatalogNames.LookupUnfindable);
        FieldClassification[] slots =
        [
            Slot() with { Unknown = new UnknownResult("no-original-bytes", new FieldKey("lookup", "lookup", "entry")) },
            Slot(),
            Slot(lost),
            Slot(Lost(CatalogNames.LookupInvalid)),
            Slot(Slot()),
            Slot(lost, lost),
        ];

        Assert.Equal(expected, Text.Report(slots[index]));
    }

    [Theory]
    [InlineData(0u, null)]
    [InlineData(0x0016EAA0u, "points into the executable's code")]
    [InlineData(0x0028CAA0u, "points into the executable's data")]
    [InlineData(0x004869D8u, "points outside this load's live blocks")]
    [InlineData(TextFixture.OtherRecorded + 0x20, "points at a block allocated from 0x123456")]
    public void PointerTarget_AnOriginalPointer_SaysWhatItPointsAt(uint original, string? expected) =>
        Assert.Equal(expected, Text.PointerTarget(TextFixture.Classified(TextFixture.Field(ValueKind.Address, 4), new VerdictTarget(EngineVerdict.NoRule), Float, TextFixture.Bytes(original))));

    [Fact]
    public void PointerTarget_AnUnknownOriginalOrAnotherKind_IsNull()
    {
        VerdictTarget target = new(EngineVerdict.NoRule);

        Assert.Null(Text.PointerTarget(TextFixture.Classified(TextFixture.Field(ValueKind.Address, 4), target, Float)));
        Assert.Null(Text.PointerTarget(TextFixture.Classified(TextFixture.Field(ValueKind.U32, 4), target, Float, TextFixture.Bytes(0x16EAA0))));
    }
}
