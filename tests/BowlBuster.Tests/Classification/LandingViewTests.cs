using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;

namespace BowlBuster.Tests.Classification;

public class LandingViewTests
{
    private const uint Float = 0x40833333;
    private const uint Sphere = TextFixture.PlatAddress + 0x100 - 0x38;

    private static readonly CatalogType Type = new("PLAT", ["Base", "PLAT"], new HashSet<string>());
    private static readonly RenderClassification Returns = ByRule(
        new RenderClassification { Effects = [Effect.None], Status = OutcomeStatus.Derived },
        new Outcome("returns") { Report = "the render returns at once: no render effect" });

    private static readonly Vocabulary Words = Vocabulary.Read(new StringReader("""
        effectKinds:
          none: Nothing changes.
          events-ignored: An object ignores events.
          lookup-drop: An object can't be found.
        unknownReasons:
          no-rule: No rule yet.
          suspected-crash: It may crash.
          no-original-bytes: Nothing shows the original.
          unknown-region: Unknown memory.
          untraced-reader: The reader isn't traced.
        """));

    private static T ByRule<T>(T ruling, Outcome outcome, string? notes = null)
        where T : Ruling => (T)((Ruling)ruling with { Rule = new Rule("live.test", "live", Type, ["id"], [outcome]) { Notes = notes }, Outcome = outcome });

    /// <summary>A field at an offset from the sphere, written whole.</summary>
    private static FieldClassification At(uint offset, FieldClassification field, uint written = Float) => field with
    {
        Field = field.Field with { Address = Sphere + offset, Writes = [new FieldWrite(new FootprintWord(offset, 4, written), 0, 0, 4)] },
    };

    private static FieldClassification Lift(string field = "id", uint value = Float, uint original = 0x3F800000) =>
        TextFixture.OnLift(field, TextFixture.Bytes(value), TextFixture.Bytes(original));

    private static FieldClassification Memory(EngineVerdict verdict, RegionName? name, RegionKind kind = RegionKind.Block) => TextFixture.Classified(
        TextFixture.Field(name, kind: kind), verdict is EngineVerdict.UnknownRegion ? new UnknownRegionTarget(TextFixture.OtherCaller) : new VerdictTarget(verdict),
        TextFixture.Bytes(Float), TextFixture.Bytes(0)) with
    { Verdict = verdict };

    private static FieldClassification Handler() => ByRule(
        At(0x38, Lift("eventHandler", 0, 0x0016EAA0) with
        {
            Written = CatalogNames.WrittenZero,
            Effects = [new Effect("events-ignored", EffectTime.Now), new Effect("events-ignored", EffectTime.Reset)],
            Status = OutcomeStatus.Derived,
            Hypotheses = [new Hypothesis("handler-idea", "live", Type, ["eventHandler"], "It stops for good.", [], HypothesisResult.Open)],
        }, 0),
        new Outcome("zeroed")
        {
            Report = "{object} ignores every event",
            Explanation = "{object} stops passing anything on, so whatever its items would do when the platform is told to act never happens, and its own links still fire.",
            Notes = "First.\nSecond.",
            Evidence = [new ExecutableEvidence("xbox", 0x15E1A0, "skips a null handler"), new RunEvidence("run-1"), new RecordingEvidence("rec-1")],
        },
        "Rule note.");

    private static string Render(Detail detail, RenderClassification render, params FieldClassification[] fields)
    {
        using StringWriter output = new() { NewLine = "\n" };
        new LandingView(TextFixture.Profile, Words, detail).Write(new LandingClassification(TextFixture.Landing(Sphere), render, fields), output);
        return output.ToString();
    }

    private static string Fields(Detail detail, params FieldClassification[] fields) => Render(detail, Returns, fields).Split("\n\n", 3)[2];

    private static void AssertText(string expected, string actual) => Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", actual);

    [Fact]
    public void Write_ALandingInBrief_CountsThenPrintsTheRenderPathAndEachField()
    {
        FieldClassification crash = ByRule(
            At(0x60, Lift("driver") with
            {
                Unknown = new UnknownResult("suspected-crash", new OutcomeKey("live.test", "crash"), new CrashWindow(CrashStage.Play, CrashStage.Play)),
                Status = OutcomeStatus.Derived,
                Traced = true,
            }),
            new Outcome("crash") { Report = "{object}'s driver becomes {value}" });
        FieldClassification noRule = At(0x58, Lift("driver")) with { Verdict = EngineVerdict.NoRule, Unknown = new UnknownResult("no-rule", new FieldKey("live", "PLAT", "driver")) };
        FieldClassification unchanged = At(0x5C, Lift(original: Float)) with { Verdict = EngineVerdict.Unchanged, Effects = [Effect.None] };

        AssertText(
            """
            2 effects · 1 suspected crash · 1 unknown

              render   The render returns at once: no render effect                              [derived]

              S+0x38   LIFT (PLAT/Mechanism) · eventHandler                          0x0016EAA0 → null
                       LIFT ignores every event
                       events-ignored now · events-ignored at the next reset · tests handler-idea   [derived]

              S+0x58   LIFT (PLAT/Mechanism) · driver                                0x3F800000 → 0x40833333
                       No rule covers PLAT.driver yet
                       unknown: no-rule

              S+0x5C   LIFT (PLAT/Mechanism) · id   already held 0x40833333 (no asset): no effect

              S+0x60   LIFT (PLAT/Mechanism) · driver                                0x3F800000 → 0x40833333
                       LIFT's driver becomes 0x40833333
                       suspected crash during play (trace complete)                              [derived]
            """,
            Render(Detail.Brief, Returns, Handler(), noRule, unchanged, crash));
    }

    [Fact]
    public void Write_AFieldInFull_AddsItsMemoryRuleAndMeanings() => AssertText(
        """
          S+0x38   LIFT (PLAT/Mechanism) · eventHandler                          0x0016EAA0 → null
                   LIFT ignores every event
                   events-ignored now · events-ignored at the next reset · tests handler-idea   [derived]
                   at        0x00900100, PLAT #3 (id 0x00009ABC), +0x100 in a block allocated from 0xCALLER
                   written   zero, over the whole field
                   original  from the capture; 0x0016EAA0 points into the executable's code
                   rule      live.test › zeroed
                   why       LIFT stops passing anything on, so whatever its items would do when the platform is told
                             to act never happens, and its own links still fire.
                   notes     First.
                             Second.
                             Rule note.
                   evidence  exe xbox 0x15E1A0: skips a null handler
                             run run-1
                             recording rec-1
                   kinds     events-ignored: An object ignores events.
                   tests     handler-idea: It stops for good.
        """.Replace("CALLER", $"{TextFixture.Profile.Live.Sites[0].Caller:X}", StringComparison.Ordinal),
        Fields(Detail.Full, Handler()));

    [Fact]
    public void Write_AFieldInHex_PrintsItsValuesInHexadecimalOnly() =>
        Assert.Contains(" 0x0016EAA0 → 0x00000000\n", Fields(Detail.Hex, Handler()), StringComparison.Ordinal);

    [Fact]
    public void Write_MemoryWithNoObject_ContinuesTheLine()
    {
        LayerPaddingName padding = new(new LayerId("B1", 2), TextFixture.Crate, TextFixture.Crate, 0);
        FieldClassification unknown = Memory(EngineVerdict.UnknownRegion, new UnknownRegionName(TextFixture.OtherCaller)) with
        {
            Unknown = new UnknownResult("unknown-region", new CallerKey(TextFixture.OtherCaller)),
        };

        AssertText(
            """
              S+0x38   padding between CRATE and CRATE, B1 layer 2: nothing reads it

              S+0x58   above this load's heap: memory no live object uses

              S+0x5C   a block allocated from 0x123456, +0x100: what this memory is isn't known
                       unknown: unknown-region
            """,
            Fields(Detail.Brief, At(0x38, Memory(EngineVerdict.Padding, padding)), At(0x58, Memory(EngineVerdict.AboveHeap, null, RegionKind.AboveHeap)), At(0x5C, unknown)));
    }

    [Fact]
    public void Write_MemoryWithNoObjectInFull_AddsItsValues() =>
        Assert.Contains("           values    0x00000000 → 0x40833333\n", Fields(Detail.Full, At(0x58, Memory(EngineVerdict.AboveHeap, null, RegionKind.AboveHeap))), StringComparison.Ordinal);

    [Theory]
    [InlineData(ByteSource.Capture, null, "from the capture")]
    [InlineData(ByteSource.Disk, null, "from the disc")]
    [InlineData(ByteSource.Allocator, null, "computed from the allocation")]
    [InlineData(null, Unavailable.NoOriginalBytes, "unknown: nothing holds it")]
    [InlineData(null, Unavailable.VolatileOriginal, "unknown: the game rebuilds it every frame")]
    public void Write_AFieldInFull_SaysWhereItsOriginalCameFrom(ByteSource? source, Unavailable? reason, string expected)
    {
        FieldBytes original = reason is { } missing ? FieldBytes.Missing(missing) : new FieldBytes(TextFixture.Bytes(0), null) { Source = source };

        Assert.Contains($"           original  {expected}\n", Fields(Detail.Full, Handler() with { Original = original }), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_ALookupSlot_IndentsTheObjectsItAffects()
    {
        LookupEntryName slot = new(5, false, TextFixture.CrateId, TextFixture.Crate);
        FieldClassification zeroed = At(0x38, TextFixture.Classified(TextFixture.Field(slot), new LookupTarget(slot), TextFixture.Bytes(0), TextFixture.Bytes(TextFixture.CrateId)), 0);
        Outcome outcome = new("dropped") { Report = "events sent to {object} are lost" };
        FieldClassification Lost(string name, uint id) => ByRule(
            zeroed with
            {
                Target = new RuleTarget(TextFixture.Lift with { ObjectName = name, Id = id }, CatalogNames.LookupUnfindable),
                Effects = [new Effect("lookup-drop", EffectTime.Now)],
                Status = OutcomeStatus.Derived,
            },
            outcome);
        FieldClassification nameless = zeroed with
        {
            Verdict = EngineVerdict.Lookup,
            Unknown = new UnknownResult("no-original-bytes", new FieldKey("lookup", "lookup", "entry")),
        };

        AssertText(
            """
              S+0x38   lookup slot 5 · id (CRATE)                                    0x00001234 → 0x00000000
                       The zero ends the probe here: 4 objects can no longer be found
                       CRATE (PLAT/Mechanism) · lookup.unfindable
                         Events sent to CRATE are lost
                         lookup-drop now                                                         [derived]
                       NEAR (PLAT/Mechanism) · lookup.unfindable · its home slot is 3, before this one
                         Events sent to NEAR are lost
                         lookup-drop now                                                         [derived]
                       HERE (PLAT/Mechanism) · lookup.unfindable · its home slot is this one
                         Events sent to HERE are lost
                         lookup-drop now                                                         [derived]
                       an object that isn't known
                         Which object this slot held isn't known
                         unknown: no-original-bytes
            """,
            Fields(Detail.Brief, zeroed with { Verdict = EngineVerdict.Lookup, Affected = [Lost("CRATE", 5), Lost("NEAR", 0x203), Lost("HERE", 0x405), nameless] }));
    }

    [Fact]
    public void Write_APartlyWrittenField_IsWhereItsFirstWrittenByteIs()
    {
        FieldClassification field = At(0x54, Lift()) with { Verdict = EngineVerdict.NoRule, Unknown = new UnknownResult("no-rule", new FieldKey("live", "PLAT", "id")) };
        FieldWrite write = new(new FootprintWord(0x58, 4, Float), 0, 4, 4);

        Assert.StartsWith("  S+0x58   LIFT", Fields(Detail.Brief, field with { Field = field.Field with { Writes = [write] } }), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_NothingChanged_SaysNoEffects() => Assert.StartsWith("no effects\n\n  render", Render(Detail.Brief, Returns), StringComparison.Ordinal);

    public static TheoryData<CrashWindow, string> Windows => new()
    {
        { CrashWindow.Event, "at its next event" },
        { CrashWindow.View, "once in view" },
        { new(CrashStage.Exit, CrashStage.Exit), "when the scene is left" },
        { new(CrashStage.Play, CrashStage.Play), "during play" },
        { new(CrashStage.Play, CrashStage.Reset), "during play or at the next reset" },
        { new(CrashStage.Play, CrashStage.Leave), "during play, at the latest when the scene resets or is left" },
        { new(CrashStage.Reset, CrashStage.Reset), "at the next reset" },
        { new(CrashStage.Reset, CrashStage.Leave), "at the next reset or when the scene is left, whichever comes first" },
    };

    [Theory]
    [MemberData(nameof(Windows))]
    public void Write_ACrash_SaysWhen(CrashWindow window, string expected)
    {
        string text = Render(Detail.Brief, Returns with { Crash = window });

        Assert.StartsWith("1 crash\n", text, StringComparison.Ordinal);
        Assert.Contains($"\n           crash {expected}  ", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(EffectTime.Now, "now")]
    [InlineData(EffectTime.Event, "at its next event")]
    [InlineData(EffectTime.Reset, "at the next reset")]
    [InlineData(EffectTime.Exit, "when the scene is left")]
    [InlineData(EffectTime.View, "once in view")]
    public void Write_AnEffect_SaysWhen(EffectTime at, string expected)
    {
        string text = Render(Detail.Brief, Returns with { Effects = [new Effect("lookup-drop", at)] });

        Assert.StartsWith("1 effect\n", text, StringComparison.Ordinal);
        Assert.Contains($"\n           lookup-drop {expected}  ", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_EveryWindowARuleCanGive_HasWords() =>
        Assert.All(RuleReader.Windows, static window => Assert.Contains("crash ", Render(Detail.Brief, Returns with { Crash = window }), StringComparison.Ordinal));
}
