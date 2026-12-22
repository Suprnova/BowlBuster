using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;
using EvilHop.Assets;

namespace BowlBuster.Tests.Classification;

public class ClassifierTests
{
    private const uint Simulated = 0x900000;
    private const uint Recorded = 0x500000;
    private const uint Caller = 0x123456;
    private const string ObjectName = "LIFT";
    private const string FlagEnabled = "flag.enabled";
    private const string Subtypes = "live:\n  PLAT: { by: platform.type, values: PlatformType }";

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly LiveType Plat = Platform.Live.Find(0x06)!;
    private static readonly LiveField BaseFlags = Plat.Fields.Single(static field => field.Name == "baseFlags");
    private static readonly LiveField PlatformTypeField = Plat.Fields.Single(static field => field.Name == "platform.type");
    private static readonly FootprintWord FloatWord = new(0x58, 4, 0x40833333);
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

    private static string RuleFile(string type, string id, string outcomes, string extra = "") => $"""
        region: live
        type: {type}
        rules:
          - id: {id}
            fields: [baseFlags]
            {extra}
            outcomes:
        {outcomes}
        """;

    private static string Outcome(string id, string rest = "unknown: untraced-reader") => $"      - {{ id: {id}, {rest}, report: r }}";

    private static string Applies(string type, string id, string extra = "") => RuleFile(type, id, Outcome("any"), extra);

    private static string Inherits(string type, string id, string when) =>
        RuleFile(type, id, Outcome("only", $"when: {{ {when} }}, unknown: untraced-reader"), "otherwise: inherit");

    private static RuleCatalog Catalog(string[] rules, params string[] hypotheses) => RuleCatalog.Create(
        Vocabulary,
        Names,
        rules.SelectMany(static yaml => Rule.ReadFile(new StringReader(yaml), Names, Vocabulary, "rules.yaml")),
        hypotheses.Select(static yaml => Hypothesis.ReadFile(new StringReader(yaml), Names, "idea.yaml")));

    private static Dictionary<uint, byte> Mechanism(params byte[] baseFlags)
    {
        Dictionary<uint, byte> recorded = new() { [Recorded + PlatformTypeField.Offset] = (byte)PlatformType.Mechanism };
        for (int index = 0; index < baseFlags.Length; index++) recorded[Recorded + BaseFlags.Offset + (uint)index] = baseFlags[index];
        return recorded;
    }

    private static LandingField InObject(LiveField? field, uint offset, uint size) => new(
        Simulated + offset,
        size,
        new LandingRegion(RegionKind.Block, Objects, offset),
        new LiveObjectName(Plat, 0, 0x1234, new AssetRef(0x1234, ObjectName, typeof(PlatformAsset)), offset, field),
        [new FieldWrite(FloatWord, 4 - size, 0, size)]);

    private static LandingField FlagsField => InObject(BaseFlags, BaseFlags.Offset, 2);

    private static Landing LandingOf(Dictionary<uint, byte> recorded, PlacedBlock block, params LandingField[] fields) => new(
        new SphereAssignment(0, Simulated), null, new LandingHeap(0, 0, 0), [], fields,
        new LandingMemory(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [block], [new LoadContext(new PresetCapture(recorded), [])]));

    private static FieldClassification Classify(RuleCatalog catalog, Dictionary<uint, byte>? recorded = null, LandingField? field = null, PredicateSet? predicates = null) =>
        new Classifier(catalog, Platform, predicates).Classify(LandingOf(recorded ?? Mechanism(1, 0), Objects, field ?? FlagsField), "TEST").Fields.Single();

    [Fact]
    public void Classify_AnObjectsRule_ComesBeforeAMoreSpecificTypesRule()
    {
        RuleCatalog catalog = Catalog([Applies("PLAT", "for-the-object", $"object: {ObjectName}"), Applies("PLAT/Mechanism", "for-mechanisms")]);

        Assert.Equal("for-the-object", Classify(catalog).Rule?.Id);
    }

    [Fact]
    public void Classify_TheMostSpecificType_ComesBeforeItsFamily()
    {
        RuleCatalog catalog = Catalog([Applies("Base", "for-bases"), Applies("PLAT/Mechanism", "for-mechanisms"), Applies("PLAT", "for-platforms")]);

        Assert.Equal("for-mechanisms", Classify(catalog).Rule?.Id);
    }

    [Fact]
    public void Classify_TwoRulesThatInheritWithoutMatching_HandTheFieldToTheThird()
    {
        RuleCatalog catalog = Catalog([Inherits("PLAT/Mechanism", "mechanisms", "written: zero"), Inherits("PLAT", "platforms", "write: partial"), Applies("Base", "bases")]);

        FieldClassification result = Classify(catalog);

        Assert.Equal(("bases", "any"), (result.Rule?.Id, result.Outcome?.Id));
    }

    [Fact]
    public void Classify_NoRuleClaimsTheField_IsNoRuleByRegionTypeAndField()
    {
        FieldClassification result = Classify(Catalog([]));

        Assert.Equal(EngineVerdict.NoRule, result.Verdict);
        Assert.Equal(new UnknownResult("no-rule", new FieldKey("live", "PLAT/Mechanism", "baseFlags")), result.Unknown);
    }

    [Fact]
    public void Classify_AValueEqualToItsOriginal_IsUnchangedBeforeAnyRule()
    {
        FieldClassification result = Classify(Catalog([Applies("PLAT", "platforms")]), Mechanism(0x83, 0x40));

        Assert.Equal((EngineVerdict.Unchanged, (Rule?)null, Effect.None), (result.Verdict, result.Rule, Assert.Single(result.Effects)));
    }

    [Fact]
    public void Classify_AFieldTheCaptureHolds_SaysWhereItsOriginalCameFrom()
    {
        FieldClassification result = Classify(Catalog([]));

        Assert.Equal((ByteSource.Capture, (ByteSource?)null), (result.Original.Source, result.Value.Source));
    }

    [Fact]
    public void Classify_NoOriginalBytes_SkipsTheShortCutAndKeepsTheTypeWhereNoSubtypeClaims()
    {
        FieldClassification result = Classify(Catalog([Applies("PLAT", "platforms")]), []);

        Assert.Equal("platforms", result.Rule?.Id);
        Assert.Equal(Unavailable.NoOriginalBytes, result.Original.Reason);
    }

    [Fact]
    public void Classify_BytesRebuiltEveryFrame_AreVolatileByTheirCaller()
    {
        PlacedBlock pool = Block(Simulated, 72_588, Platform.Sites.ModelPool);
        LandingField field = new(Simulated, 4, new LandingRegion(RegionKind.Block, pool, 0), new UnknownRegionName(0), [new FieldWrite(FloatWord, 0, 0, 4)]);
        Landing landing = LandingOf([], pool, field);

        FieldClassification result = new Classifier(Catalog([]), Platform).Classify(landing, "TEST").Fields.Single();

        Assert.Equal(EngineVerdict.Volatile, result.Verdict);
        Assert.Equal(new UnknownResult("volatile-original", new CallerKey(Platform.Sites.ModelPool)), result.Unknown);
    }

    [Fact]
    public void Classify_AnUnavailableConditionBehindAFalseOne_SkipsTheOutcome()
    {
        string rule = RuleFile("PLAT", "platforms", $"{Outcome("zeroed", $"when: {{ written: zero, {FlagEnabled}: gained }}, unknown: untraced-reader")}\n{Outcome("other")}");

        FieldClassification result = Classify(Catalog([rule]));

        Assert.Equal("other", result.Outcome?.Id);
    }

    [Fact]
    public void Classify_AnUnavailableConditionAlone_StopsTheRuleWithItsUnknown()
    {
        string rule = RuleFile("PLAT", "platforms", $"{Outcome("gained", $"when: {{ {FlagEnabled}: gained }}, unknown: untraced-reader")}\n{Outcome("other")}");

        FieldClassification result = Classify(Catalog([rule]), predicates: new PredicateSet([]));

        Assert.Equal(("platforms", (Outcome?)null), (result.Rule?.Id, result.Outcome));
        Assert.Equal(new UnknownResult("no-predicate", new PredicateKey(FlagEnabled, Platform.Platform)), result.Unknown);
        Assert.Equal(ConditionValue.Missing(Unavailable.NoPredicate), Assert.Single(result.Conditions).Value);
    }

    [Fact]
    public void Classify_AnImplementedPredicate_ChoosesTheOutcomeAndIsRecorded()
    {
        string rule = RuleFile("PLAT", "platforms", $"{Outcome("gained", $"when: {{ {FlagEnabled}: gained }}, unknown: untraced-reader")}\n{Outcome("other")}");
        PredicateSet predicates = new([new Fixed(FlagEnabled, Platform.Platform, ConditionValue.Of("same"))]);

        FieldClassification result = Classify(Catalog([rule]), predicates: predicates);

        Assert.Equal("other", result.Outcome?.Id);
        Assert.Empty(result.Conditions);
    }

    [Fact]
    public void Classify_ARuleThatShowsPredicates_RecordsThemAfterTheTestedConditions()
    {
        string rule = RuleFile("PLAT", "platforms", $"{Outcome("whole", "when: { write: whole }, unknown: untraced-reader")}\n{Outcome("other")}", "shows: [stream.downstream, persistence.width]");
        PredicateSet predicates = new([new Fixed("persistence.width", Platform.Platform, ConditionValue.Of("3"))]);

        FieldClassification result = Classify(Catalog([rule]), predicates: predicates);

        Assert.Equal(
            [new(CatalogNames.Write, ConditionValue.Of("whole")), new("stream.downstream", ConditionValue.Missing(Unavailable.NoPredicate)), new("persistence.width", ConditionValue.Of("3"))],
            result.Conditions);
    }

    [Fact]
    public void Classify_ARuleThatCovers_RecordsTheCoveredConditionOnce()
    {
        string outcomes = $"{Outcome("listed", "when: { ring.controlled: true }, unknown: untraced-reader")}\n{Outcome("unlisted", "when: { ring.controlled: false }, unknown: untraced-reader")}";
        string rule = RuleFile("PLAT", "platforms", outcomes, "covers: ring.controlled");
        PredicateSet predicates = new([new Fixed("ring.controlled", Platform.Platform, ConditionValue.Of(false))]);

        FieldClassification result = Classify(Catalog([rule]), predicates: predicates);

        Assert.Equal(("unlisted", "ring.controlled"), (result.Outcome?.Id, Assert.Single(result.Conditions).Key));
    }

    [Fact]
    public void Classify_ARuleStoppedByACondition_StillRecordsWhatItShows()
    {
        string rule = RuleFile("PLAT", "platforms", $"{Outcome("gained", $"when: {{ {FlagEnabled}: gained }}, unknown: untraced-reader")}\n{Outcome("other")}", "shows: [persistence.width]");

        FieldClassification result = Classify(Catalog([rule]), predicates: new PredicateSet([]));

        Assert.Equal([FlagEnabled, "persistence.width"], result.Conditions.Select(static condition => condition.Key));
    }

    [Fact]
    public void Classify_AnOutcomesUnknown_IsKeyedByRuleAndOutcome() =>
        Assert.Equal(new UnknownResult("untraced-reader", new OutcomeKey("platforms", "any")), Classify(Catalog([Applies("PLAT", "platforms")])).Unknown);

    [Fact]
    public void Classify_ATracedDerivedCrash_IsASuspect()
    {
        string rule = RuleFile("PLAT", "platforms", Outcome("crashes", "crash: { from: play, by: reset }, status: derived, traced: full, evidence: ['exe xbox 0x15E1A0: reads it']"));

        FieldClassification result = Classify(Catalog([rule]));

        Assert.Null(result.Crash);
        Assert.Equal(new UnknownResult("suspected-crash", new OutcomeKey("platforms", "crashes"), new CrashWindow(CrashStage.Play, CrashStage.Reset)), result.Unknown);
        Assert.Equal((OutcomeStatus.Derived, true), (result.Status, result.Traced));
    }

    [Fact]
    public void Classify_AnObservedCrash_IsACrash()
    {
        string rule = RuleFile("PLAT", "platforms", Outcome("crashes", "crash: { from: exit, by: exit }, status: observed, evidence: ['run a']"));

        FieldClassification result = Classify(Catalog([rule]));

        Assert.Equal((new CrashWindow(CrashStage.Exit, CrashStage.Exit), (UnknownResult?)null), (result.Crash, result.Unknown));
    }

    [Theory]
    [InlineData("4.1f", true)]
    [InlineData("zero", false)]
    public void Classify_AHypothesis_IsListedWhenItsConditionsMatch(string written, bool listed)
    {
        string hypothesis = $$"""
            id: idea
            match: { region: live, type: PLAT, fields: [baseFlags], when: { written: {{written}} } }
            idea: An idea.
            basis: [an invented section]
            result: open
            """;

        FieldClassification result = Classify(Catalog([Applies("PLAT", "platforms")], hypothesis));

        Assert.Equal(listed, result.Hypotheses.Any(static idea => idea.Id == "idea"));
    }

    [Fact]
    public void Classify_AHypothesisOnAnUnimplementedPredicate_IsNotListed()
    {
        const string hypothesis = """
            id: idea
            match: { region: live, type: PLAT, fields: [baseFlags], when: { flag.enabled: gained } }
            idea: An idea.
            basis: [an invented section]
            result: open
            """;

        Assert.Empty(Classify(Catalog([Applies("PLAT", "platforms")], hypothesis)).Hypotheses);
    }

    [Fact]
    public void Classify_BytesTheLayoutDoesntName_AreAnUnnamedFieldByOffset()
    {
        FieldClassification result = Classify(Catalog([]), field: InObject(null, 0x2B0, 4));

        Assert.Equal(new UnknownResult("unnamed-field", new FieldKey("live", "PLAT/Mechanism", "+0x2B0")), result.Unknown);
    }

    [Fact]
    public void Classify_Padding_ChangesNothing()
    {
        LandingField field = new(Simulated - 4, 4, new LandingRegion(RegionKind.Padding, Objects, 4), null, [new FieldWrite(FloatWord, 0, 0, 4)]);

        FieldClassification result = Classify(Catalog([]), field: field);

        Assert.Equal((EngineVerdict.Padding, Effect.None, (UnknownResult?)null), (result.Verdict, Assert.Single(result.Effects), result.Unknown));
    }

    [Fact]
    public void Classify_ABlocksHeader_IsAnUnknownRegionByItsCaller()
    {
        LandingField field = new(Simulated - 8, 4, new LandingRegion(RegionKind.Header, Objects, 4), null, [new FieldWrite(FloatWord, 0, 0, 4)]);

        Assert.Equal(new UnknownResult("unknown-region", new CallerKey(Caller)), Classify(Catalog([]), field: field).Unknown);
    }

    [Fact]
    public void Classify_EveryField_IsClassifiedInOrder()
    {
        LandingField[] fields = [FlagsField, InObject(null, 0x2B0, 4)];

        LandingClassification result = new Classifier(Catalog([]), Platform).Classify(LandingOf(Mechanism(1, 0), Objects, fields), "TEST");

        Assert.Equal(fields, result.Fields.Select(static field => field.Field));
    }

    private const string BucketAdd = "render.bucket-add";

    private const string RenderRule = $$"""
        region: render
        rules:
          - id: render.bucket
            outcomes:
              - { id: returns, when: { {{BucketAdd}}: returns }, effects: [{ kind: none }], status: modelled, report: r }
              - { id: other, unknown: untraced-reader, report: r }
        """;

    private static RenderClassification Render(RuleCatalog catalog, PredicateSet? predicates = null) =>
        new Classifier(catalog, Platform, predicates).Classify(LandingOf(Mechanism(1, 0), Objects, FlagsField), "TEST").Render;

    [Fact]
    public void Classify_TheRenderPath_IsClassifiedOnceByTheRenderRule()
    {
        PredicateSet predicates = new([new Fixed(BucketAdd, Platform.Platform, ConditionValue.Of("returns"))]);

        RenderClassification render = Render(Catalog([RenderRule]), predicates);

        Assert.Equal(("render.bucket", "returns", Effect.None), (render.Rule?.Id, render.Outcome?.Id, Assert.Single(render.Effects)));
    }

    [Fact]
    public void Classify_TheRenderPathsPredicate_SeesTheLandingWithNoField()
    {
        Seen seen = new(BucketAdd, Platform.Platform);

        Render(Catalog([RenderRule]), new PredicateSet([seen]));

        Assert.IsNotType<FieldContext>(seen.Context);
    }

    [Fact]
    public void Classify_TheRenderPathsPredicateNotImplemented_IsNoPredicate() =>
        Assert.Equal(new UnknownResult("no-predicate", new PredicateKey(BucketAdd, Platform.Platform)), Render(Catalog([RenderRule]), new PredicateSet([])).Unknown);

    [Fact]
    public void Classify_TheRenderPathWithNoRule_IsNoRuleForTheRegion() =>
        Assert.Equal(new UnknownResult("no-rule", new FieldKey("render", "render", "")), Render(Catalog([])).Unknown);

    [Fact]
    public void Classify_ARenderHypothesis_IsListedOnTheRenderPathOnly()
    {
        const string hypothesis = """
            id: idea
            match: { region: render }
            idea: An idea.
            basis: [an invented section]
            result: open
            """;
        Classifier classifier = new(Catalog([RenderRule], hypothesis), Platform);

        LandingClassification result = classifier.Classify(LandingOf(Mechanism(1, 0), Objects, FlagsField), "TEST");

        Assert.Equal("idea", Assert.Single(result.Render.Hypotheses).Id);
        Assert.Empty(result.Fields.Single().Hypotheses);
    }

    private sealed class Seen(string name, string platform) : IPredicate
    {
        public ConditionContext? Context { get; private set; }

        public string Name => name;

        public string Platform => platform;

        public ConditionValue Evaluate(ConditionContext context)
        {
            Context = context;
            return ConditionValue.Of("returns");
        }
    }

    private sealed class Fixed(string name, string platform, ConditionValue value) : IPredicate
    {
        public string Name => name;

        public string Platform => platform;

        public ConditionValue Evaluate(ConditionContext context) => value;
    }
}
