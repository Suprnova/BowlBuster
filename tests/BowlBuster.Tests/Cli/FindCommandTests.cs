using BowlBuster.Cli;
using BowlBuster.Tests.Recordings;
using System.Text.Json.Nodes;
using static BowlBuster.Tests.Recordings.ScriptedScenes;

namespace BowlBuster.Tests.Cli;

public sealed class FindCommandTests : IDisposable
{
    private const string AnyScene = "platform-freeze";
    private const string OtherScenes = "checkpoint-disable-defeated";

    private readonly StringWriter output = new();
    private readonly StringWriter error = new();
    private readonly ScriptedLibraryFolder folder = new ScriptedLibraryFolder()
        .Add("one", new ScriptedGame(OriginStart).Run(Origin, 3).Run(Target, 4));

    public void Dispose()
    {
        output.Dispose();
        error.Dispose();
        folder.Dispose();
    }

    private int Run(string hypothesis, params string[] options) => CommandLineApp.Run(
        ["find", "--hypothesis", hypothesis, "--recordings", folder.Path, "--catalog", Path.Combine(AppContext.BaseDirectory, "catalog"), .. options], output, error);

    [Fact]
    public void Find_NothingMatches_SaysWhatItSearched()
    {
        int exitCode = Run(AnyScene, "--max-loads", "2");

        Assert.Equal(CommandLineApp.Success, exitCode);
        Assert.Matches(@"searched +1 origin\(s\) into TARG, up to 2 load\(s\) apart, on every phase\r?\nfound +no chain\r?\n$", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void Find_NoLengthGiven_SearchesUpToTheDefault()
    {
        int exitCode = Run(AnyScene);

        Assert.Equal(CommandLineApp.Success, exitCode);
        Assert.Contains("up to 150 load(s) apart", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Find_AsJson_RecordsWhatItSearched()
    {
        Run(AnyScene, "--max-loads", "2", "--json");

        JsonNode result = JsonNode.Parse(output.ToString())!;
        Assert.Equal(2, result["maxLoads"]!.GetValue<int>());
        Assert.Equal("TARG", result["targets"]![0]!.GetValue<string>());
        Assert.Empty(result["chains"]!.AsArray());
    }

    [Fact]
    public void Find_PreferringALevelWithoutFillers_ExitsUsage() => Assert.Equal(CommandLineApp.Usage, Run(AnyScene, "--prefer", "TARG"));

    [Fact]
    public void Find_FillersForNoChain_ExitsUsage() => Assert.Equal(CommandLineApp.Usage, Run(AnyScene, "--fillers", "0"));

    [Theory]
    [InlineData("no-such-idea", "1", CommandLineApp.Usage)]
    [InlineData(AnyScene, "0", CommandLineApp.Usage)]
    [InlineData(OtherScenes, "1", CommandLineApp.Rejected)]
    public void Find_ThatCantBeRun_SaysWhy(string hypothesis, string maxLoads, int expected)
    {
        Assert.Equal(expected, Run(hypothesis, "--max-loads", maxLoads));
        Assert.NotEqual("", error.ToString());
        Assert.Equal("", output.ToString());
    }
}
