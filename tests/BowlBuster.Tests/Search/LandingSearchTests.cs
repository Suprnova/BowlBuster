using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Search;
using BowlBuster.Simulation;
using BowlBuster.Tests.Recordings;
using BowlBuster.Tests.Simulation;

namespace BowlBuster.Tests.Search;

public class LandingSearchTests
{
    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly LoadKey OriginKey = new("ORIG", Costumes.None);
    private static readonly LoadKey FillerKey = new("FILL", Costumes.None);
    private static readonly LoadKey TargetKey = new("TARG", Costumes.None);

    private readonly RecordingLibrary library = new(
    [
        RecordingLibraryTests.Validated(new ScriptedGame(ScriptedScenes.OriginStart).Run(ScriptedScenes.Origin, 3).Run(ScriptedScenes.Filler, 4).Run(ScriptedScenes.Target, 5).Recording),
    ]);

    private static Vocabulary ReadVocabulary()
    {
        using StreamReader reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Catalog", "Catalogs", "valid", "vocabulary.yaml"));
        return Vocabulary.Read(reader);
    }

    private static Hypothesis Idea(string id, string when = "") => Hypothesis.ReadFile(
        new StringReader($$"""
            id: {{id}}
            match: { region: render{{when}} }
            idea: An idea.
            basis: [an invented reading]
            result: open
            """),
        new CatalogNames(Platform),
        $"{id}.yaml");

    private static string InScene(string scene) => $", when: {{ scene: {scene} }}";

    private LandingSearch Search(params Hypothesis[] hypotheses) => new(
        Platform,
        library,
        () => new ChainSimulator(Platform, library),
        new Classifier(RuleCatalog.Create(ReadVocabulary(), new CatalogNames(Platform), [], hypotheses), Platform));

    [Fact]
    public void Origins_AreTheLoadsThatSetTheSphere() => Assert.Equal([OriginKey], Search().Origins);

    [Fact]
    public void Targets_AHypothesisAboutEveryScene_AreTheLoadsWithALanding() =>
        Assert.Equal([FillerKey, TargetKey], Search().Targets([Idea("anywhere")]));

    [Fact]
    public void Targets_HypothesesAboutScenes_AreThoseOfAnyOfThem()
    {
        LandingSearch search = Search();

        Assert.Equal([TargetKey], search.Targets([Idea("here", InScene("TARG"))]));
        Assert.Equal([FillerKey, TargetKey], search.Targets([Idea("here", InScene("TARG")), Idea("there", InScene("FILL"))]));
    }

    [Fact]
    public void Find_AHypothesisEveryLandingMatches_FindsEveryLengthOnEveryPhaseShortestFirst()
    {
        Hypothesis idea = Idea("here", InScene("TARG"));

        IReadOnlyList<FoundChain> found = Search(idea).Find([idea], 3);

        Assert.Equal(
            ["ORIG > TARG [target: 1st, 2nd, 3rd or 4th]", "ORIG > non-SB x1 > TARG [target: 1st, 2nd, 3rd or 4th]", "ORIG > non-SB x2 > TARG [target: 1st, 2nd, 3rd or 4th]"],
            found.Select(static chain => chain.Chain.ToString()));
        Assert.All(found.SelectMany(static chain => chain.Landings), landing => Assert.Same(idea, Assert.Single(landing.Matches).Hypothesis));
    }

    [Fact]
    public void Find_AHypothesisNotSearchedFor_IsNotAMatch()
    {
        Hypothesis wanted = Idea("elsewhere", InScene("FILL"));
        Hypothesis other = Idea("here", InScene("TARG"));

        IReadOnlyList<FoundChain> found = Search(wanted, other).Find([wanted], 2);

        Assert.All(found, static chain => Assert.Equal("FILL", chain.Chain.Target.Level));
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void Find_NoLoadsAtAll_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => Search().Find([], 0));
}
