using BowlBuster.Catalog;
using BowlBuster.Platforms;

namespace BowlBuster.Tests.Catalog;

public class RuleReadingTests
{
    private const string Counter = """
        region: live
        type: CNTR
        rules:
          - id: live.counter.count
            fields: [count]
            notes: The count and state share one word.
            outcomes:
              - id: zeroed
                when: { written: zero, write: whole }
                effects: [{ kind: counter-expiry, at: event }]
                status: derived
                evidence: ["exe xbox 0x146B96: sends Expired when the count is 0 or below"]
                report: "{object} runs out at its next step"
                explanation: >
                  The counter reaches zero, so the next time it counts it runs out.
              - id: float
                when: { written: [4.1f, both] }
                unknown: suspected-crash
                suspect: { from: play, by: reset }
                report: suspected crash once {object} counts
              - id: partial
                unknown: partial-write
                report: part of {field} was written
        """;

    private readonly CatalogNames names = new CatalogNames(PlatformProfile.XboxNtscU)
        .WithSubtypes(new StringReader("live:\n  PLAT: { by: platform.type, values: PlatformType }"));

    private readonly Vocabulary vocabulary = Vocabulary.Read(new StringReader("""
        effectKinds:
          none: Nothing changes.
          counter-expiry: A counter runs out.
          events-ignored: An object ignores events.
          memory-write: The game writes elsewhere.
        unknownReasons:
          suspected-crash: Maybe a crash.
          partial-write: Part of the field.
          untraced-reader: No trace.
        """));

    private IReadOnlyList<Rule> Read(string yaml) => Rule.ReadFile(new StringReader(yaml), names, vocabulary, "rules.yaml");

    private CatalogException ReadFailing(string yaml) => Assert.Throws<CatalogException>(() => Read(yaml));

    private static string WithOutcome(string outcome, string rule = "", string fields = "[count]") => $$"""
        region: live
        type: CNTR
        rules:
          - id: live.counter.count
            fields: {{fields}}
            {{rule}}
            outcomes:
              - { id: only, {{outcome}} }
        """;

    private static string WithOutcomes(string rule, params string[] outcomes) => $$"""
        region: live
        type: Base
        rules:
          - id: live.base.rule
            {{rule}}
            outcomes:
        {{string.Concat(outcomes.Select(static outcome => $"      - {{ {outcome} }}\n"))}}
        """;

    [Fact]
    public void ReadFile_Rule_ReadsItsTypeFieldsAndNotes()
    {
        Rule rule = Assert.Single(Read(Counter));

        Assert.Equal(("live.counter.count", "live", "CNTR"), (rule.Id, rule.Region, rule.Type.Name));
        Assert.Equal(["count"], rule.Fields);
        Assert.Equal("The count and state share one word.", rule.Notes);
        Assert.Equal(["zeroed", "float", "partial"], rule.Outcomes.Select(static outcome => outcome.Id));
    }

    [Fact]
    public void ReadFile_OutcomeWithEffects_ReadsWhenEffectsEvidenceAndText()
    {
        Outcome zeroed = Read(Counter)[0].Outcomes[0];

        Assert.Equal(["zero"], zeroed.When["written"]);
        Assert.Equal(["whole"], zeroed.When["write"]);
        Assert.Equal([new Effect("counter-expiry", EffectTime.Event)], zeroed.Effects);
        Assert.Equal((OutcomeStatus.Derived, false), (zeroed.Status, zeroed.Traced));
        Assert.Equal([new ExecutableEvidence("xbox", 0x146B96, "sends Expired when the count is 0 or below")], zeroed.Evidence);
        Assert.Equal("{object} runs out at its next step", zeroed.Report);
        Assert.Equal("The counter reaches zero, so the next time it counts it runs out.", zeroed.Explanation);
    }

    [Fact]
    public void ReadFile_SuspectedCrash_ReadsItsWindowAndNoStatus()
    {
        Outcome suspect = Read(Counter)[0].Outcomes[1];

        Assert.Equal(["4.1f", "both"], suspect.When["written"]);
        Assert.Equal(("suspected-crash", new CrashWindow(CrashStage.Play, CrashStage.Reset)), (suspect.Unknown, suspect.Suspect));
        Assert.Null(suspect.Status);
        Assert.Empty(suspect.When.Keys.Except(["written"]));
    }

    [Fact]
    public void ReadFile_LastOutcome_HasNoConditions() =>
        Assert.Empty(Read(Counter)[0].Outcomes[2].When);

    [Fact]
    public void ReadFile_TracedCrash_IsRead()
    {
        Outcome outcome = Assert.Single(Read(WithOutcome(
            "crash: view, status: derived, traced: full, evidence: ['exe xbox 0x1B58ED: writes the centre through the pointer'], report: crashes in view")).Single().Outcomes);

        Assert.Equal((CrashWindow.View, true), (outcome.Crash, outcome.Traced));
    }

    [Fact]
    public void ReadFile_ObservedCrash_IsRead()
    {
        Outcome outcome = Assert.Single(Read(WithOutcome(
            "crash: { from: exit, by: exit }, status: observed, evidence: ['run 2026-12-01-a', 'recording acceptance-2'], report: crashes on exit")).Single().Outcomes);

        Assert.Equal([new RunEvidence("2026-12-01-a"), new RecordingEvidence("acceptance-2")], outcome.Evidence);
    }

    [Fact]
    public void ReadFile_NoEffectModelled_IsRead() =>
        Assert.Equal(
            [new Effect("none", null)],
            Read(WithOutcome("effects: [{ kind: none }], status: modelled, report: nothing")).Single().Outcomes.Single().Effects);

    [Fact]
    public void ReadFile_RuleWithAnObject_ReadsIt() =>
        Assert.Equal("COUNTER_01", Read(WithOutcome("unknown: untraced-reader, report: r", "object: COUNTER_01")).Single().ObjectName);

    [Fact]
    public void ReadFile_CoveredCondition_NeedsNoFinalOutcome()
    {
        Rule rule = Read(WithOutcomes(
            "fields: [eventHandler]\n    covers: ring.controlled",
            "id: listed, when: { ring.controlled: true }, unknown: untraced-reader, report: r",
            "id: unlisted, when: { ring.controlled: false }, unknown: untraced-reader, report: r")).Single();

        Assert.Equal("ring.controlled", rule.Covers);
    }

    [Fact]
    public void ReadFile_Shows_AreReadInOrder() =>
        Assert.Equal(["stream.downstream", "persistence.width"], Read(WithOutcome("unknown: untraced-reader, report: r", "shows: [stream.downstream, persistence.width]")).Single().Shows);

    [Fact]
    public void ReadFile_NoShows_ShowsNothing() =>
        Assert.Empty(Read(WithOutcome("unknown: untraced-reader, report: r")).Single().Shows);

    [Theory]
    [InlineData("shows: [persistence.width]", "when: { write: whole }, report: \"{persistence.width} bits\"")]
    [InlineData("covers: ring.controlled", "when: { ring.controlled: [true, false] }, report: \"{ring.controlled}\"")]
    [InlineData("", "when: { written: zero }, report: \"{written}\"")]
    public void ReadFile_APlaceholderNamingAConditionTheResultRecords_IsAccepted(string rule, string text)
    {
        string yaml = WithOutcomes($"fields: [eventHandler]\n    {rule}", $"id: only, {text}, unknown: untraced-reader", "id: other, unknown: untraced-reader, report: r");

        Assert.Single(Read(yaml));
    }

    [Fact]
    public void ReadFile_APlaceholderNamingAPredicateTheRuleDoesntRecord_Throws() =>
        Assert.Contains(ReadFailing(WithOutcome("unknown: untraced-reader, report: \"{persistence.width} bits\"")).Problems, static found => found.Contains("'{persistence.width}' isn't one", StringComparison.Ordinal));

    [Fact]
    public void ReadFile_APlaceholderAnotherOutcomeTests_Throws()
    {
        string yaml = WithOutcomes("fields: [eventHandler]", "id: zeroed, when: { written: zero }, unknown: untraced-reader, report: r", "id: other, unknown: untraced-reader, report: \"{written}\"");

        Assert.Contains(ReadFailing(yaml).Problems, static found => found.Contains("'{written}' isn't one", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("written: zero")]
    [InlineData("write: whole")]
    public void ReadFile_ARenderOutcomeTestingAFieldsCondition_Throws(string when)
    {
        string yaml = $$"""
            region: render
            rules:
              - id: render.bucket
                outcomes:
                  - { id: only, when: { {{when}} }, unknown: untraced-reader, report: r }
                  - { id: other, unknown: untraced-reader, report: r }
            """;

        Assert.Contains(ReadFailing(yaml).Problems, static found => found.Contains("no field, so 'when' can't test", StringComparison.Ordinal));
    }

    [Fact]
    public void ReadFile_InheritingRule_NeedsNoFinalOutcome() =>
        Assert.True(Read(WithOutcomes(
            "fields: [eventHandler]\n    otherwise: inherit",
            "id: zeroed, when: { written: zero }, unknown: untraced-reader, report: r")).Single().Inherits);

    [Fact]
    public void ReadFile_TypeOmittedInARegionOfOneLayout_IsTheRegions() =>
        Assert.Equal("walk", Read("""
            region: walk
            rules:
              - { id: walk.record.pointer, fields: [object], outcomes: [{ id: any, unknown: untraced-reader, report: r }] }
            """).Single().Type.Name);

    [Fact]
    public void ReadFile_Subtype_IsItsType() =>
        Assert.Equal(["Base", "Entity", "PLAT", "PLAT/Mechanism"], Read("""
            region: live
            type: PLAT/Mechanism
            rules:
              - { id: live.platform.mechanism.rotation-pointer, fields: [mech.rotptr], outcomes: [{ id: any, unknown: untraced-reader, report: r }] }
            """).Single().Type.Chain);

    [Fact]
    public void ReadFile_RenderRule_ClaimsNoFields() =>
        Assert.Empty(Read("""
            region: render
            rules:
              - id: render.bucket
                covers: render.bucket-add
                outcomes:
                  - { id: returns, when: { render.bucket-add: [returns, above-heap] }, effects: [{ kind: none }], status: modelled, report: r }
                  - { id: mapped, when: { render.bucket-add: [culled-writes, unculled-writes] }, effects: [{ kind: memory-write, at: view }], unknown: untraced-reader, status: modelled, report: "writes into {target}" }
                  - { id: other, when: { render.bucket-add: [in-view-faults, culled-faults, unculled-faults, unsettled, no-original-bytes, volatile] }, unknown: suspected-crash, suspect: view, report: "{block}" }
            """).Single().Fields);

    [Theory]
    [InlineData("region: live\nrules: []", "has several")]
    [InlineData("region: hud\nrules: []", "no region 'hud'")]
    [InlineData("type: CNTR\nrules: []", "names no region")]
    [InlineData("region: live\ntype: COUNTER\nrules: []", "no type 'COUNTER'")]
    [InlineData("region: live\ntype: CNTR", "has no rules")]
    public void ReadFile_FileWithoutAType_Throws(string yaml, string problem) =>
        Assert.Contains(problem, Assert.Single(ReadFailing(yaml).Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("unknown: untraced-reader, report: r", "otherwise: always", "can only be 'inherit'")]
    [InlineData("unknown: untraced-reader, report: r", "object: ' '", "object is blank")]
    [InlineData("unknown: untraced-reader, report: r", "covers: scene", "can all be listed")]
    [InlineData("unknown: untraced-reader, report: r", "covers: lookup", "can all be listed")]
    [InlineData("unknown: untraced-reader, report: r", "shows: [written]", "it shows 'written', which isn't a predicate")]
    [InlineData("unknown: untraced-reader, report: r", "shows: [colour]", "it shows 'colour', which isn't a predicate")]
    [InlineData("unknown: untraced-reader, report: r", "shows: [persistence.width, persistence.width]", "more than once")]
    public void ReadFile_RuleBreakingARule_Throws(string outcome, string rule, string problem) =>
        Assert.Contains(problem, Assert.Single(ReadFailing(WithOutcome(outcome, rule)).Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("[counts]", "no field 'counts'")]
    [InlineData("[count, count]", "names 'count' twice")]
    public void ReadFile_RuleClaimingFieldsWrongly_Throws(string fields, string problem) =>
        Assert.Contains(problem, Assert.Single(ReadFailing(WithOutcome("unknown: untraced-reader, report: r", fields: fields)).Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("when: { written: one }, unknown: untraced-reader, report: r", "can't be 'one'")]
    [InlineData("when: { written: [] }, unknown: untraced-reader, report: r", "needs a value")]
    [InlineData("when: { colour: red }, unknown: untraced-reader, report: r", "no condition 'colour'")]
    [InlineData("when: { object.type: CNTR }, unknown: untraced-reader, report: r", "chosen on their own")]
    [InlineData("when: {}, unknown: untraced-reader, report: r", "'when' is empty")]
    [InlineData("effects: [{ kind: explodes, at: now }], status: modelled, report: r", "no effect kind 'explodes'")]
    [InlineData("effects: [{ kind: counter-expiry }], status: modelled, report: r", "needs 'at'")]
    [InlineData("effects: [{ kind: counter-expiry, at: soon }], status: modelled, report: r", "needs 'at'")]
    [InlineData("effects: [{ kind: none, at: now }], status: modelled, report: r", "'none' has no time")]
    [InlineData("effects: [{ kind: none }, { kind: counter-expiry, at: now }], status: modelled, report: r", "can't sit beside")]
    [InlineData("unknown: no-idea, report: r", "no unknown reason 'no-idea'")]
    [InlineData("unknown: suspected-crash, report: r", "gives its window")]
    [InlineData("unknown: untraced-reader, suspect: view, report: r", "gives its window")]
    [InlineData("unknown: suspected-crash, suspect: soon, report: r", "'suspect' is")]
    [InlineData("unknown: suspected-crash, suspect: { from: exit, by: play }, report: r", "'suspect' is")]
    [InlineData("unknown: suspected-crash, suspect: { from: play }, report: r", "'suspect' is")]
    [InlineData("report: r", "says nothing")]
    [InlineData("crash: view, unknown: suspected-crash, suspect: view, status: observed, evidence: ['run a'], report: r", "not both")]
    public void ReadFile_OutcomeBreakingARule_Throws(string outcome, string problem) =>
        Assert.Contains(ReadFailing(WithOutcome(outcome)).Problems, found => found.Contains(problem, StringComparison.Ordinal));

    [Theory]
    [InlineData("effects: [{ kind: none }], report: r", "needs a status")]
    [InlineData("unknown: untraced-reader, status: modelled, report: r", "has no status")]
    [InlineData("unknown: untraced-reader, evidence: ['run a'], report: r", "cites no evidence")]
    [InlineData("effects: [{ kind: none }], status: proven, report: r", "observed, derived or modelled")]
    [InlineData("effects: [{ kind: none }], status: derived, report: r", "supports 'modelled', not 'derived'")]
    [InlineData("effects: [{ kind: none }], status: modelled, evidence: ['exe xbox 0x10: reads it'], report: r", "supports 'derived', not 'modelled'")]
    [InlineData("effects: [{ kind: none }], status: derived, evidence: ['exe xbox 0x10: reads it', 'run a'], report: r", "supports 'observed', not 'derived'")]
    [InlineData("effects: [{ kind: none }], status: derived, evidence: ['exe ps2 0x10: reads it'], report: r", "no known platform")]
    [InlineData("effects: [{ kind: none }], status: derived, evidence: ['the code reads it'], report: r", "isn't 'run <id>'")]
    [InlineData("effects: [{ kind: none }], status: derived, evidence: ['exe xbox 0x10:'], report: r", "isn't 'run <id>'")]
    [InlineData("effects: [{ kind: none }], status: modelled, traced: full, report: r", "only a derived outcome is traced")]
    [InlineData("effects: [{ kind: none }], status: derived, traced: partly, evidence: ['exe xbox 0x10: reads it'], report: r", "can only be 'full'")]
    [InlineData("crash: view, status: derived, evidence: ['exe xbox 0x10: reads it'], report: r", "write 'unknown: suspected-crash'")]
    [InlineData("crash: view, status: modelled, report: r", "write 'unknown: suspected-crash'")]
    public void ReadFile_OutcomeWithEvidenceThatDoesNotFit_Throws(string outcome, string problem) =>
        Assert.Contains(ReadFailing(WithOutcome(outcome)).Problems, found => found.Contains(problem, StringComparison.Ordinal));

    [Theory]
    [InlineData("unknown: untraced-reader", "needs a report")]
    [InlineData("unknown: untraced-reader, report: \"first\\nsecond\"", "one line")]
    [InlineData("unknown: untraced-reader, report: r, explanation: the pointer at 0x2A4 is read", "holds no address")]
    [InlineData("unknown: untraced-reader, report: \"{target} is written\"", "'{target}' isn't one the region fills")]
    [InlineData("unknown: untraced-reader, report: r, explanation: \"{owner} breaks\"", "explanation's '{owner}'")]
    public void ReadFile_OutcomeWithTextThatDoesNotFit_Throws(string outcome, string problem) =>
        Assert.Contains(problem, Assert.Single(ReadFailing(WithOutcome(outcome)).Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("id: live.Counter")]
    [InlineData("id: live..counter")]
    [InlineData("id: ''")]
    public void ReadFile_MalformedRuleId_Throws(string id) =>
        Assert.Contains(ReadFailing(WithOutcome("unknown: untraced-reader, report: r").Replace("id: live.counter.count", id, StringComparison.Ordinal)).Problems,
            static problem => problem.Contains("an ID is", StringComparison.Ordinal));

    [Fact]
    public void ReadFile_MalformedOutcomeId_Throws() =>
        Assert.Contains(ReadFailing(WithOutcome("unknown: untraced-reader, report: r").Replace("id: only", "id: Only.One", StringComparison.Ordinal)).Problems,
            static problem => problem.Contains("an ID is", StringComparison.Ordinal));

    [Fact]
    public void ReadFile_CoveredConditionWithAnUnmappedValue_NamesIt() =>
        Assert.Contains("no outcome maps 'false'", Assert.Single(ReadFailing(WithOutcomes(
            "fields: [eventHandler]\n    covers: ring.controlled",
            "id: listed, when: { ring.controlled: true }, unknown: untraced-reader, report: r")).Problems), StringComparison.Ordinal);

    [Fact]
    public void ReadFile_LastOutcomeWithConditions_IsNotTotal() =>
        Assert.Contains("has no result", Assert.Single(ReadFailing(WithOutcomes(
            "fields: [eventHandler]",
            "id: zeroed, when: { written: zero }, unknown: untraced-reader, report: r")).Problems), StringComparison.Ordinal);

    [Fact]
    public void ReadFile_OutcomeAfterOneThatAlwaysApplies_IsUnreachable() =>
        Assert.Contains("never reached", Assert.Single(ReadFailing(WithOutcomes(
            "fields: [eventHandler]",
            "id: any, unknown: untraced-reader, report: r",
            "id: zeroed, when: { written: zero }, unknown: untraced-reader, report: r")).Problems), StringComparison.Ordinal);

    [Fact]
    public void ReadFile_TwoOutcomesWithOneId_Throws() =>
        Assert.Contains("more than one outcome", Assert.Single(ReadFailing(WithOutcomes(
            "fields: [eventHandler]",
            "id: any, when: { written: zero }, unknown: untraced-reader, report: r",
            "id: any, unknown: untraced-reader, report: r")).Problems), StringComparison.Ordinal);

    [Fact]
    public void ReadFile_TwoRulesWithOneId_Throws() =>
        Assert.Contains("More than one rule", Assert.Single(ReadFailing("""
            region: walk
            rules:
              - { id: walk.record, fields: [object], outcomes: [{ id: any, unknown: untraced-reader, report: r }] }
              - { id: walk.record, fields: [flags], outcomes: [{ id: any, unknown: untraced-reader, report: r }] }
            """).Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("region: render\nrules:\n  - { id: render.bucket, fields: [flags], outcomes: [{ id: any, unknown: untraced-reader, report: r }] }", "render region has no fields")]
    [InlineData("region: walk\nrules:\n  - { id: walk.record, outcomes: [{ id: any, unknown: untraced-reader, report: r }] }", "it names no fields.")]
    [InlineData("region: walk\nrules:\n  - { id: walk.record, fields: [object] }", "no outcomes")]
    public void ReadFile_RuleWithFieldsItCannotHave_Throws(string yaml, string problem) =>
        Assert.Contains(problem, Assert.Single(ReadFailing(yaml).Problems), StringComparison.Ordinal);

    [Fact]
    public void ReadFile_UnknownKey_ThrowsWithTheLine() =>
        Assert.StartsWith("Line 11,", Assert.Single(ReadFailing(Counter.Replace("status: derived", "state: derived", StringComparison.Ordinal)).Problems), StringComparison.Ordinal);

    [Fact]
    public void ReadFile_ProblemsInTwoRules_ListsEach()
    {
        CatalogException exception = ReadFailing("""
            region: walk
            rules:
              - { id: walk.a, fields: [objects], outcomes: [{ id: any, unknown: untraced-reader, report: r }] }
              - { id: walk.b, fields: [object], outcomes: [{ id: any, unknown: no-idea, report: r }] }
            """);

        Assert.Equal(2, exception.Problems.Count);
        Assert.Equal("rules.yaml", exception.File);
    }
}
