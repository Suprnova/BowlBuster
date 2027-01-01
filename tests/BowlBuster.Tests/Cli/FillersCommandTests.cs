using BowlBuster.Cli;
using BowlBuster.Tests.Recordings;
using System.Text.Json.Nodes;
using static BowlBuster.Tests.Recordings.ScriptedScenes;

namespace BowlBuster.Tests.Cli;

public sealed class FillersCommandTests : IDisposable
{
    private readonly StringWriter output = new();
    private readonly StringWriter error = new();
    private readonly ScriptedLibraryFolder folder = new ScriptedLibraryFolder()
        .Add("one", new ScriptedGame(OriginStart).Run(Origin, 3).Run(Filler, 4).Run(Target, 5));

    public void Dispose()
    {
        output.Dispose();
        error.Dispose();
        folder.Dispose();
    }

    private int Run(string chain, params string[] options) => CommandLineApp.Run(
        ["fillers", chain, "--recordings", folder.Path, "--catalog", Path.Combine(AppContext.BaseDirectory, "catalog"), .. options], output, error);

    [Fact]
    public void Fillers_AShape_ListsTheLevelsAtEachPosition()
    {
        int exitCode = Run("ORIG > non-SB x2 > TARG [target: 1st]");

        Assert.Equal(CommandLineApp.Success, exitCode);
        Assert.Matches(@"rated +FILL, TARG\r?\n\r?\nTarget on the 1st load\r?\n  position 1\r?\n    clean    FILL\b", output.ToString());
        Assert.Matches(@"  position 2\r?\n    clean    none\r?\n    unknown  FILL\b", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void Fillers_AsJson_RatesEachLevelWithItsLanding()
    {
        Run("ORIG > non-SB x1 > TARG [target: 1st]", "--json");

        JsonNode level = JsonNode.Parse(output.ToString())!["phases"]![0]!["positions"]![0]!["levels"]![0]!;
        Assert.Equal("FILL", level["scene"]!.GetValue<string>());
        Assert.Equal("clean", level["rating"]!.GetValue<string>());
        Assert.Equal("above-heap", level["landing"]!["render"]!["outcome"]!.GetValue<string>());
    }

    [Fact]
    public void Fillers_WithAPlan_PrintsTheFinishedChainAndItsCheck()
    {
        Run("ORIG > non-SB x1 > TARG [target: 1st]", "--plan");

        Assert.Matches(@"Target on the 1st load\r?\n  plan       ORIG > FILL > TARG \[target: 1st\]\r?\n             clean throughout · 0 level switch\(es\)\r?\n", output.ToString());
    }

    [Fact]
    public void Fillers_WithAPlanAsJson_HoldsTheFinishedChain()
    {
        Run("ORIG > non-SB x1 > TARG [target: 1st]", "--plan", "--json");

        JsonNode plan = JsonNode.Parse(output.ToString())!["phases"]![0]!["plan"]!;
        Assert.Equal("ORIG > FILL > TARG [target: 1st]", plan["chain"]!.GetValue<string>());
        Assert.Equal("clean", plan["fillers"]![0]!["rating"]!.GetValue<string>());
    }

    [Fact]
    public void Fillers_PreferringALevel_PlansWithIt()
    {
        Run("ORIG > non-SB x1 > TARG [target: 1st]", "--plan", "--prefer", "TARG, FILL");

        Assert.Equal("", error.ToString());
        Assert.Contains("  plan       ORIG > ", output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--prefer", "FILL")]
    [InlineData("--plan", "--prefer", "ORIG")]
    [InlineData("--plan", "--prefer", "NONE")]
    public void Fillers_PreferenceThatCantBeUsed_ExitsUsage(params string[] options)
    {
        Assert.Equal(CommandLineApp.Usage, Run("ORIG > non-SB x1 > TARG", options));
        Assert.NotEqual("", error.ToString());
    }

    [Theory]
    [InlineData("ORIG", CommandLineApp.Usage)]
    [InlineData("ORIG > FILL > TARG", CommandLineApp.Usage)]
    [InlineData("ORIG > non-SB x1 > NONE", CommandLineApp.Rejected)]
    [InlineData("FILL > non-SB x1 > TARG", CommandLineApp.Rejected)]
    public void Fillers_ThatCantBeRated_SaysWhy(string chain, int expected)
    {
        Assert.Equal(expected, Run(chain));
        Assert.NotEqual("", error.ToString());
        Assert.Equal("", output.ToString());
    }
}
