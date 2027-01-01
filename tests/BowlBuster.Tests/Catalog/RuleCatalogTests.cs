using BowlBuster.Catalog;
using BowlBuster.Platforms;

namespace BowlBuster.Tests.Catalog;

public class RuleCatalogTests
{
    private const string Counter = """
        region: live
        type: CNTR
        rules:
          - id: live.counter.count
            fields: [count]
            outcomes:
              - { id: zeroed, when: { written: [zero, both] }, effects: [{ kind: counter-expiry, at: event }], status: modelled, report: "{object} runs out" }
              - { id: other, unknown: untraced-reader, report: "{field} changed" }
        """;

    private const string CounterHypothesis = """
        id: counter-expiry-links
        match: { region: live, type: CNTR, fields: [count], when: { written: zero } }
        idea: Its links fire.
        basis: [an invented section]
        result: open
        """;

    private readonly CatalogNames names = new CatalogNames(PlatformProfile.XboxNtscU)
        .WithSubtypes(new StringReader("live:\n  PLAT: { by: platform.type, values: PlatformType }"));

    private readonly Vocabulary vocabulary;

    public RuleCatalogTests()
    {
        using StreamReader reader = File.OpenText(Path.Combine(Fixture("valid"), "vocabulary.yaml"));
        vocabulary = Vocabulary.Read(reader);
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Catalog", "Catalogs", name);

    private IReadOnlyList<Rule> Rules(string yaml) => Rule.ReadFile(new StringReader(yaml), names, vocabulary, "rules.yaml");

    private static string RuleFile(string type, string id, string fields, string rest = "", bool inherits = false) => $$"""
        region: live
        type: {{type}}
        rules:
          - id: {{id}}
            fields: {{fields}}
            {{rest}}
            {{(inherits ? "otherwise: inherit" : "")}}
            outcomes:
              - { id: zeroed, when: { written: zero }, unknown: untraced-reader, report: r }
              {{(inherits ? "" : "- { id: other, unknown: untraced-reader, report: r }")}}
        """;

    private RuleCatalog Create(params string[] files) =>
        RuleCatalog.Create(vocabulary, names, files.SelectMany(Rules), [Hypothesis.ReadFile(new StringReader(CounterHypothesis), names, "counter-expiry-links.yaml")]);

    private IReadOnlyList<string> Problems(params string[] files) => Assert.Throws<CatalogException>(() => Create(files)).Problems;

    [Fact]
    public void Load_Catalog_ReadsRulesInEveryFolderAndHypotheses()
    {
        RuleCatalog catalog = RuleCatalog.Load(Fixture("valid"), PlatformProfile.XboxNtscU);

        Assert.Equal(["live.counter.count", "live.platform.mechanism.kind"], catalog.Rules.Select(static rule => rule.Id));
        Assert.Equal("counter-expiry-links", Assert.Single(catalog.Hypotheses).Id);
        Assert.Equal("PLAT", Assert.Single(catalog.Names.Discriminators).Type);
    }

    [Fact]
    public void Load_FilesWithProblems_ListsEveryFile()
    {
        CatalogLoadException exception = Assert.Throws<CatalogLoadException>(() => RuleCatalog.Load(Fixture("broken"), PlatformProfile.XboxNtscU));

        Assert.Equal(["hypotheses/counter-expiry-links.yaml", "rules/live/CNTR.yaml"], exception.Files.Select(static file => file.File).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Outcomes_Catalog_ListsEachWithItsRule()
    {
        RuleCatalog catalog = Create(Counter);

        Assert.Equal(
            [("live.counter.count", "zeroed"), ("live.counter.count", "other")],
            catalog.Outcomes.Select(static pair => (pair.Rule.Id, pair.Outcome.Id)));
        Assert.Same(catalog.Rules[0], catalog.Outcomes.First().Rule);
    }

    [Fact]
    public void UnusedKinds_Catalog_ListsKindsNoOutcomeNames() =>
        Assert.Equal(["none", "events-ignored"], Create(Counter).UnusedKinds);

    [Fact]
    public void Create_TwoRulesWithOneId_Throws() =>
        Assert.Contains("More than one rule has the ID 'live.counter.count'.", Problems(Counter, RuleFile("Base", "live.counter.count", "[eventHandler]")));

    [Theory]
    [InlineData("CNTR", "", "[count]")]
    [InlineData("CNTR", "object: COUNTER_01", "[count]")]
    public void Create_TwoRulesClaimingOneField_Throws(string type, string objectName, string fields) =>
        Assert.Contains(
            Problems(RuleFile(type, "live.counter.first", fields, objectName), RuleFile(type, "live.counter.second", fields, objectName)),
            static problem => problem.Contains("'live.counter.first' and 'live.counter.second' all claim 'count' of CNTR", StringComparison.Ordinal));

    [Fact]
    public void Create_OneFieldForAnObjectAndForEveryObject_IsTwoClaims() =>
        Assert.Equal(2, Create(RuleFile("CNTR", "live.counter.one", "[count]", "object: COUNTER_01"), Counter).Rules.Count);

    [Theory]
    [InlineData("Entity", "Base", "")]
    [InlineData("PLAT/Mechanism", "PLAT", "")]
    [InlineData("SIMP", "SIMP", "object: SIMP_01")]
    [InlineData("SIMP", "Base", "object: SIMP_01")]
    public void Create_RuleInheritingFromARuleAbove_IsAccepted(string type, string above, string objectName) =>
        Assert.Equal(2, Create(RuleFile(type, "live.inheriting", "[eventHandler]", objectName, inherits: true), RuleFile(above, "live.above", "[eventHandler]")).Rules.Count);

    [Theory]
    [InlineData("Entity", "PLAT")]
    [InlineData("SIMP", "PLAT")]
    [InlineData("Base", "Base")]
    public void Create_RuleInheritingWithNothingAbove_Throws(string type, string other) =>
        Assert.Contains(
            "Rule 'live.inheriting' inherits 'eventHandler', but no rule above it claims it.",
            Problems(RuleFile(type, "live.inheriting", "[eventHandler]", inherits: true), RuleFile(other, "live.other", "[eventHandler]", "object: SOME_OBJECT")));

    [Fact]
    public void Create_VocabularyWithoutAClassifierReason_NamesIt()
    {
        Vocabulary withoutReason = Vocabulary.Read(new StringReader("effectKinds: { none: Nothing. }\nunknownReasons: { no-rule: No rule. }"));

        IReadOnlyList<string> problems = Assert.Throws<CatalogException>(() => RuleCatalog.Create(withoutReason, names, [], [])).Problems;

        Assert.Equal(RuleCatalog.ClassifierReasons.Count - 1, problems.Count);
        Assert.Contains(problems, static problem => problem.Contains("'unnamed-field'", StringComparison.Ordinal));
    }

    [Fact]
    public void Hash_SameCatalog_IsStableHexadecimal()
    {
        string hash = Create(Counter).Hash;

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, Create(Counter).Hash);
    }

    [Theory]
    [InlineData("report: \"{object} runs out\"", "report: \"{object} expires\", explanation: It stops., notes: Reworded")]
    [InlineData("[zero, both]", "[both, zero]")]
    public void Hash_RewordedOrReordered_IsUnchanged(string text, string with) =>
        Assert.Equal(Create(Counter).Hash, Create(Counter.Replace(text, with, StringComparison.Ordinal)).Hash);

    [Fact]
    public void Hash_RulesInAnotherOrder_IsUnchanged()
    {
        string other = RuleFile("Base", "live.base.event-handler", "[eventHandler]");

        Assert.Equal(Create(Counter, other).Hash, Create(other, Counter).Hash);
    }

    [Theory]
    [InlineData("[zero, both]", "[zero]")]
    [InlineData("at: event", "at: now")]
    [InlineData("status: modelled", "status: derived, evidence: ['exe xbox 0x10: reads it']")]
    [InlineData("unknown: untraced-reader", "unknown: no-predicate")]
    [InlineData("fields: [count]", "fields: [count]\n    object: COUNTER_01")]
    [InlineData("fields: [count]", "fields: [count]\n    shows: [persistence.width]")]
    public void Hash_ChangedClassification_Changes(string text, string with) =>
        Assert.NotEqual(Create(Counter).Hash, Create(Counter.Replace(text, with, StringComparison.Ordinal)).Hash);

    [Theory]
    [InlineData("report: \"{object} runs out\"", "report: \"{object} expires\"")]
    [InlineData("kind: counter-expiry, at: event", "kind: counter-expiry, at: now")]
    [InlineData("status: modelled", "status: derived, evidence: ['exe xbox 0x10: reads it']")]
    [InlineData("unknown: untraced-reader", "unknown: no-predicate")]
    [InlineData("status: modelled", "status: observed, evidence: ['run r1'], crash: event")]
    public void MatchHash_ChangedOutcomeContent_IsUnchanged(string text, string with)
    {
        RuleCatalog before = Create(Counter);
        RuleCatalog after = Create(Counter.Replace(text, with, StringComparison.Ordinal));

        Assert.Equal(before.MatchHash, after.MatchHash);
    }

    [Theory]
    [InlineData("[zero, both]", "[zero]")]
    [InlineData("id: zeroed", "id: cleared")]
    [InlineData("fields: [count]", "fields: [count]\n    object: COUNTER_01")]
    [InlineData("fields: [count]", "fields: [count]\n    shows: [persistence.width]")]
    public void MatchHash_ChangedMatching_Changes(string text, string with) =>
        Assert.NotEqual(Create(Counter).MatchHash, Create(Counter.Replace(text, with, StringComparison.Ordinal)).MatchHash);

    [Fact]
    public void MatchHash_OutcomesInAnotherOrder_Changes()
    {
        const string First = "- { id: zeroed, when: { written: zero }, unknown: untraced-reader, report: r }";
        const string Second = "- { id: both, when: { written: both }, unknown: untraced-reader, report: r }";
        static string File(string first, string second) => $$"""
            region: live
            type: CNTR
            rules:
              - id: live.counter.count
                fields: [count]
                outcomes:
                  {{first}}
                  {{second}}
                  - { id: other, unknown: untraced-reader, report: r }
            """;

        Assert.NotEqual(Create(File(First, Second)).MatchHash, Create(File(Second, First)).MatchHash);
    }

    [Fact]
    public void MatchHash_AnotherSubtype_Changes()
    {
        CatalogNames plain = new(PlatformProfile.XboxNtscU);

        Assert.NotEqual(RuleCatalog.Create(vocabulary, plain, [], []).MatchHash, RuleCatalog.Create(vocabulary, names, [], []).MatchHash);
    }

    [Theory]
    [InlineData("when: { written: zero }", "when: { written: both }", true)]
    [InlineData("fields: [count]", "fields: [state]", false)]
    public void MatchHash_ChangedHypothesis_ChangesOnlyWithItsClaim(string text, string with, bool same)
    {
        string Hash(string yaml) => RuleCatalog.Create(vocabulary, names, [], [Hypothesis.ReadFile(new StringReader(yaml), names, "counter-expiry-links.yaml")]).MatchHash;

        Assert.Equal(same, Hash(CounterHypothesis) == Hash(CounterHypothesis.Replace(text, with, StringComparison.Ordinal)));
    }
}
