using BowlBuster.Catalog;
using BowlBuster.Platforms;

namespace BowlBuster.Tests.Catalog;

public class HypothesisReadingTests
{
    private const string Source = "counter-expiry-links.yaml";

    private const string CounterExpiry = """
        id: counter-expiry-links
        match:
          region: live
          type: CNTR
          fields: [count]
          when: { written: zero, scene: [TR01, SC02] }
        idea: >
          Its Expired links fire at its next step.
        basis: ["effects 6.4 A Counter's live count zeroed", "runtime-model 2.7 The Counter"]
        result: open
        notes: Needs a predicate on what the links do.
        """;

    private readonly CatalogNames names = new CatalogNames(PlatformProfile.XboxNtscU)
        .WithSubtypes(new StringReader("live:\n  PLAT: { by: platform.type, values: PlatformType }"));

    private Hypothesis Read(string yaml, string source = Source) => Hypothesis.ReadFile(new StringReader(yaml), names, source);

    private IReadOnlyList<string> Problems(string yaml) => Assert.Throws<CatalogException>(() => Read(yaml)).Problems;

    private static string Replacing(string text, string with) => CounterExpiry.Replace(text, with, StringComparison.Ordinal);

    [Fact]
    public void ReadFile_OpenHypothesis_ReadsEveryPart()
    {
        Hypothesis hypothesis = Read(CounterExpiry);

        Assert.Equal(("counter-expiry-links", "live", "CNTR", HypothesisResult.Open), (hypothesis.Id, hypothesis.Region, hypothesis.Type.Name, hypothesis.Result));
        Assert.Equal(["count"], hypothesis.Fields);
        Assert.Equal(["zero"], hypothesis.When["written"]);
        Assert.Equal(["TR01", "SC02"], hypothesis.When["scene"]);
        Assert.Equal("Its Expired links fire at its next step.", hypothesis.Idea);
        Assert.Equal(["effects 6.4 A Counter's live count zeroed", "runtime-model 2.7 The Counter"], hypothesis.Basis);
        Assert.Equal("Needs a predicate on what the links do.", hypothesis.Notes);
        Assert.Empty(hypothesis.Evidence);
        Assert.Null(hypothesis.ObjectName);
    }

    [Theory]
    [InlineData("confirmed", HypothesisResult.Confirmed)]
    [InlineData("ruled-out", HypothesisResult.RuledOut)]
    public void ReadFile_SettledHypothesis_ReadsItsResultAndEvidence(string written, HypothesisResult result)
    {
        Hypothesis hypothesis = Read(Replacing("result: open", $"result: {written}\nevidence: ['run 2026-12-01-a', 'recording goofy-freeze']"));

        Assert.Equal(result, hypothesis.Result);
        Assert.Equal([new RunEvidence("2026-12-01-a"), new RecordingEvidence("goofy-freeze")], hypothesis.Evidence);
    }

    [Fact]
    public void ReadFile_HypothesisAboutOneObjectOfASubtype_ReadsBoth()
    {
        Hypothesis hypothesis = Read("""
            id: goofy-driver
            match: { region: live, type: PLAT/Mechanism, fields: [motion.kind], object: GOOFY_PLAT_AHEAD_DRIVER }
            idea: Writes to it do nothing.
            basis: [effects 6.6 The Goofy freeze]
            result: open
            """, "goofy-driver.yaml");

        Assert.Equal(("PLAT/Mechanism", "GOOFY_PLAT_AHEAD_DRIVER"), (hypothesis.Type.Name, hypothesis.ObjectName));
        Assert.Empty(hypothesis.When);
    }

    [Fact]
    public void ReadFile_IdThatIsNotTheFilesName_Throws() =>
        Assert.Contains("isn't the file's name, 'counter-expiry'", Assert.Single(Assert.Throws<CatalogException>(() => Read(CounterExpiry, "hypotheses/counter-expiry.yaml")).Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("id: counter-expiry-links", "id: Counter-Expiry", "An ID is")]
    [InlineData("  region: live\n", "", "names no region")]
    [InlineData("  region: live\n", "  region: asset\n", "asset fields can't be checked yet")]
    [InlineData("  type: CNTR\n", "", "names no type, and region 'live' has several")]
    [InlineData("type: CNTR", "type: COUNTER", "no type 'COUNTER'")]
    [InlineData("fields: [count]", "fields: [counts]", "no field 'counts'")]
    [InlineData("  fields: [count]\n", "", "names no fields")]
    [InlineData("scene: [TR01, SC02]", "scene: [TR1]", "can't be 'TR1'")]
    [InlineData("written: zero", "object: CNTR_01", "can't test 'object'")]
    [InlineData("when: { written: zero, scene: [TR01, SC02] }", "object: ' '", "object is blank")]
    [InlineData("idea: >\n  Its Expired links fire at its next step.", "idea: ' '", "no idea")]
    [InlineData("basis: [\"effects 6.4 A Counter's live count zeroed\", \"runtime-model 2.7 The Counter\"]", "basis: []", "Its basis")]
    [InlineData("basis: [\"effects 6.4 A Counter's live count zeroed\", \"runtime-model 2.7 The Counter\"]", "basis: ['']", "Its basis")]
    [InlineData("result: open", "result: settled", "Its result is open, confirmed, ruled-out")]
    [InlineData("result: open", "result: open\nevidence: ['run a']", "An open hypothesis cites no evidence")]
    [InlineData("result: open", "result: confirmed", "cites the run or recording")]
    [InlineData("result: open", "result: confirmed\nevidence: ['exe xbox 0x146B96: sends Expired']", "readings of the executable go in its basis")]
    public void ReadFile_HypothesisBreakingARule_Throws(string text, string with, string problem) =>
        Assert.Contains(Problems(Replacing(text, with)), found => found.Contains(problem, StringComparison.Ordinal));

    [Fact]
    public void ReadFile_NoMatch_SaysSo() =>
        Assert.Contains("It has no match.", Problems("id: counter-expiry-links\nidea: i\nbasis: [b]\nresult: open"));

    [Fact]
    public void ReadFile_UnknownKey_ThrowsWithTheLine() =>
        Assert.StartsWith("Line 9,", Assert.Single(Problems(Replacing("basis:", "bases:"))), StringComparison.Ordinal);

    [Fact]
    public void ReadFile_SeveralProblems_ListsEach() =>
        Assert.Equal(2, Problems(Replacing("fields: [count]", "fields: [counts]").Replace("result: open", "result: maybe", StringComparison.Ordinal)).Count);
}
