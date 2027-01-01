using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Search;
using BowlBuster.Simulation;
using BowlBuster.Tests.Recordings;
using BowlBuster.Tests.Simulation;

namespace BowlBuster.Tests.Search;

public class FillerSearchTests
{
    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly RuleCatalog Rules = RuleCatalog.Load(Path.Combine(AppContext.BaseDirectory, "catalog"), Platform);

    private readonly FillerSearch search;

    public FillerSearchTests()
    {
        RecordingLibrary library = new(
        [
            RecordingLibraryTests.Validated(new ScriptedGame(ScriptedScenes.OriginStart).Run(ScriptedScenes.Origin, 3).Run(ScriptedScenes.Filler, 4).Run(ScriptedScenes.Target, 5).Recording),
        ]);
        search = new(Platform, library, () => new ChainSimulator(Platform, library), new Classifier(Rules, Platform));
    }

    private IReadOnlyList<FillerPhase> Rate(string chain) => search.Rate(Chain.Parse(chain), static scene => scene);

    private static IEnumerable<LandingRating> Ratings(FillerPhase phase, string scene) =>
        phase.Positions.Select(position => position.Levels.Single(level => level.Scene == scene).Rating);

    [Fact]
    public void Candidates_AreTheLoadsThatKeepTheSphere() => Assert.Equal(["FILL", "TARG"], search.Candidates);

    [Fact]
    public void Rate_AShape_RatesEveryCandidateAtEveryPositionOnEveryPhase()
    {
        IReadOnlyList<FillerPhase> phases = Rate("ORIG > non-SB x2 > TARG");

        Assert.Equal([Phase.First, Phase.Second, Phase.Third, Phase.Fourth], phases.Select(static phase => phase.TargetPhase));
        Assert.All(phases, static phase => Assert.Equal([1, 2], phase.Positions.Select(static position => position.Position)));
        Assert.All(phases.SelectMany(static phase => phase.Positions), static position => Assert.Equal(["FILL", "TARG"], position.Levels.Select(static level => level.Scene)));
    }

    [Fact]
    public void Rate_ALevelWhoseHeapReachesTheSphereInPlay_IsCleanOnlyTheFirstTime()
    {
        FillerPhase phase = Assert.Single(Rate("ORIG > non-SB x2 > TARG [target: 1st]"));

        Assert.Equal([LandingRating.Clean, LandingRating.Unknown], Ratings(phase, "FILL"));
        Assert.Empty(phase.Positions[0].Levels[0].Reasons);
        Assert.Equal("no-original-bytes", Assert.Single(phase.Positions[1].Levels[0].Reasons).Unknown?.Reason);
    }

    [Fact]
    public void Rate_ANamedFiller_KeepsItsPlace()
    {
        FillerPhase phase = Assert.Single(Rate("ORIG > FILL > non-SB x1 > TARG [target: 1st]"));

        Assert.Equal(2, Assert.Single(phase.Positions).Position);
        Assert.Equal([LandingRating.Unknown], Ratings(phase, "FILL"));
    }

    [Fact]
    public void Rate_FromTheFileLoad_HasTheOnePhaseItsLoadsGive() =>
        Assert.Equal(Phase.First, Assert.Single(Rate("[load] > burn x1 > ORIG > non-SB x1 > TARG")).TargetPhase);

    [Fact]
    public void Plan_TheFinishedChain_IsRatedAsSimulated()
    {
        Chain chain = Chain.Parse("ORIG > FILL > non-SB x1 > TARG [target: 1st]");

        FillerPlan plan = Assert.Single(search.Plan(chain, static scene => scene, search.Rate(chain, static scene => scene), []));

        Assert.Equal("ORIG > FILL x2 > TARG [target: 1st]", plan.Chain?.ToString());
        Assert.Equal([(1, LandingRating.Clean), (2, LandingRating.Unknown)], plan.Fillers.Select(static filler => (filler.Position, filler.Rating)));
        Assert.Equal(0, plan.Switches);
    }

    [Fact]
    public void Plan_FoundChains_AreThePlansOfEachOnItsOwn()
    {
        FoundChain[] found = [.. Enumerable.Range(1, 4).Select(static k => new FoundChain(
            Chain.Parse(k is 1 ? "ORIG > TARG" : $"ORIG > non-SB x{k - 1} > TARG"), [.. PhaseSet.All.Phases.Select(static phase => new FoundLanding(phase, null!, []))]))];

        IReadOnlyList<IReadOnlyList<FillerPlan>> plans = search.Plan(found, []);

        Assert.Empty(plans[0]);
        Assert.All(found.Zip(plans).Skip(1), pair =>
        {
            IReadOnlyList<FillerPlan> alone = search.Plan(pair.First.Chain, static scene => scene, search.Rate(pair.First.Chain, static scene => scene), []);
            Assert.Equal(alone.Select(Text), pair.Second.Select(Text));
        });

        static string Text(FillerPlan plan) => $"{plan.TargetPhase} {plan.Chain} {string.Join(", ", plan.Fillers)}";
    }

    [Fact]
    public void Rate_NothingToFill_Throws() => Assert.Throws<ArgumentException>(() => Rate("ORIG > FILL > TARG"));
}
