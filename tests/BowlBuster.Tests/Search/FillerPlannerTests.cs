using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Loads;
using BowlBuster.Search;
using BowlBuster.Simulation;

namespace BowlBuster.Tests.Search;

public class FillerPlannerTests
{
    private const uint Sphere = 0x900000;

    /// <summary>
    /// Plans from a word per level, one letter a position: <c>c</c>lean, unkno<c>w</c>n, <c>x</c> unsafe, <c>s</c> clean but
    /// shifting its save, <c>a</c>bove its heap, and <c>p</c> above its heap at the cutoff and past the sphere in play.
    /// Every level but an <c>a</c> covers the sphere.
    /// </summary>
    private static FillerChoice Choose(params (string Scene, string Ratings)[] levels) => Choose(new string?[levels[0].Ratings.Length], false, [], levels);

    private static FillerChoice Choose(string?[] named, bool namedCovers, string[] preferred, params (string Scene, string Ratings)[] levels)
    {
        SimulatedLoad Load(int position) => new(position, new LoadNumber(position + 1), null, LoadStatus.Landed, new SphereAssignment(0, Sphere), null, namedCovers ? Sphere + 1 : Sphere);

        return FillerPlanner.Choose(
            named,
            "TARG",
            [.. Enumerable.Range(0, named.Length + 2).Select(Load)],
            [.. named.Index().Where(static load => load.Item is null).Select(load => new FillerPosition(load.Index + 1, [.. levels.Select(level => Rated(level.Scene, load.Index + 1, level.Ratings[load.Index]))]))],
            preferred);
    }

    private static RatedFiller Rated(string scene, int position, char rating) => new(
        Phase.First,
        position,
        scene,
        rating switch { 'w' => LandingRating.Unknown, 'x' => LandingRating.Unsafe, _ => LandingRating.Clean },
        rating is 's',
        rating is 'a' or 'p',
        rating is not 'a',
        new LandingResult(new RenderResult(), []),
        []);

    [Fact]
    public void Choose_ALevelCleanThroughout_IsKept() =>
        Assert.Equal(["BBBB", "BBBB", "BBBB"], Choose(("AAAA", "ccx"), ("BBBB", "ccc")).Scenes);

    [Fact]
    public void Choose_NoLevelLastsTheWholeChain_SwitchesOnceToTheLongestRun() =>
        Assert.Equal(["BBBB", "BBBB", "CCCC", "CCCC"], Choose(("AAAA", "cxcx"), ("BBBB", "ccxx"), ("CCCC", "xxcc")).Scenes);

    [Fact]
    public void Choose_TheLevelInUseTurnsUnknown_SwitchesToACleanOne() =>
        Assert.Equal(["AAAA", "AAAA", "BBBB"], Choose(("AAAA", "ccw"), ("BBBB", "xxc")).Scenes);

    [Fact]
    public void Choose_PreferredLevels_ComeInTheirOrderWhereverTheyAreAsGood() =>
        Assert.Equal(["CCCC", "BBBB", "CCCC", "AAAA"], Choose(new string?[4], false, ["CCCC", "BBBB"], ("AAAA", "cccc"), ("BBBB", "ccxw"), ("CCCC", "cxcw")).Scenes);

    [Fact]
    public void Choose_OnlyAnUnknownLevelIsLeft_TakesIt() => Assert.Equal(["AAAA", "AAAA"], Choose(("AAAA", "cw"), ("BBBB", "xx")).Scenes);

    [Fact]
    public void Choose_EveryLevelIsUnsafe_StopsAtThePosition()
    {
        FillerChoice choice = Choose(("AAAA", "cx"), ("BBBB", "cx"));

        Assert.Equal(2, choice.StoppedAt);
    }

    [Fact]
    public void Choose_AnAboveHeapLevelAfterACoveringOne_CountsAsUnknown() =>
        Assert.Equal(["BBBB", "CCCC"], Choose(("AAAA", "xa"), ("BBBB", "cx"), ("CCCC", "xc")).Scenes);

    [Fact]
    public void Choose_ALevelThatReachesTheSphereInPlay_IsCleanOnce() =>
        Assert.Equal(["AAAA", "AAAA"], Choose(("AAAA", "aa"), ("BBBB", "pp")).Scenes);

    [Theory]
    [InlineData(false, "AAAA")]
    [InlineData(true, "BBBB")]
    public void Choose_AfterANamedFiller_DependsOnWhetherItCoveredTheSphere(bool covers, string expected) =>
        Assert.Equal(["NAME", expected], Choose(["NAME", null], covers, [], ("AAAA", "-a"), ("BBBB", "-c")).Scenes);

    [Fact]
    public void Choose_ALevelThatShiftedItsSave_IsNotUsedAgain() =>
        Assert.Equal(["AAAA", "BBBB"], Choose(("AAAA", "sc"), ("BBBB", "xw")).Scenes);

    [Fact]
    public void Choose_TheTargetWouldShiftItsSave_IsNotUsed() => Assert.Equal(["ZZZZ"], Choose(("TARG", "s"), ("ZZZZ", "w")).Scenes);
}
