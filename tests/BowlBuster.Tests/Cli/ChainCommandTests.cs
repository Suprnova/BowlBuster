using BowlBuster.Cli;
using BowlBuster.Tests.Recordings;
using System.Text.Json.Nodes;
using static BowlBuster.Tests.Recordings.ScriptedScenes;

namespace BowlBuster.Tests.Cli;

public sealed class ChainCommandTests : IDisposable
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
        ["chain", chain, "--recordings", folder.Path, "--catalog", Path.Combine(AppContext.BaseDirectory, "catalog"), .. options], output, error);

    [Fact]
    public void Chain_FromTheFileLoad_PrintsWhatEveryLoadWrites()
    {
        int exitCode = Run("[load] > burn x1 > ORIG > FILL > TARG");

        string text = output.ToString();
        Assert.Equal(CommandLineApp.Success, exitCode);
        Assert.Matches(@"recordings +1 from ", text);
        Assert.Contains("Target on the 1st load", text, StringComparison.Ordinal);
        Assert.Matches(@"ORIG · position 0 · load 3 · sets S to 0x[0-9A-F]{8}\r?\n", text);
        Assert.Matches(@"FILL · position 1 · load 4 · S = 0x[0-9A-F]{8}\r?\n", text);
        Assert.Matches(@"TARG · position 2 · load 5 · S = 0x[0-9A-F]{8}\r?\n", text);
        Assert.Contains("  render   ", text, StringComparison.Ordinal);
        Assert.Equal("", error.ToString());
    }

    [Theory]
    [InlineData("ORIG > TARG", new[] { "1st", "2nd", "3rd", "4th" })]
    [InlineData("ORIG > TARG [target: 3rd or 4th]", new[] { "3rd", "4th" })]
    public void Chain_Shape_PrintsEachPhaseItsTargetMayBeOn(string shape, string[] expected)
    {
        Run(shape);

        Assert.Equal(expected, output.ToString().Split('\n').Where(static line => line.StartsWith("Target on the ", StringComparison.Ordinal)).Select(static line => line.Split(' ')[3]));
    }

    [Fact]
    public void Chain_Full_NamesTheRecordingBehindEachLoad()
    {
        Run("ORIG > TARG [target: 1st]", "--full");

        Assert.Contains("replayed from synthetic-1, segment 0, load 4", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Chain_AsJson_PrintsOneLineWithEveryLoad()
    {
        Run("[load] > burn x1 > ORIG > TARG", "--json");

        JsonNode result = JsonNode.Parse(Assert.Single(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)))!;
        JsonArray loads = result["phases"]![0]!["loads"]!.AsArray();
        Assert.Equal(["sets-sphere", "landed"], loads.Select(static load => load!["status"]!.GetValue<string>()));
        Assert.Null(loads[0]!["landing"]);
        Assert.NotEmpty(loads[1]!["landing"]!["fields"]!.AsArray());
        Assert.Equal("synthetic-1", loads[1]!["source"]!["recording"]!.GetValue<string>());
    }

    [Fact]
    public void Chain_LoadsWithNoRecording_NamesEachOnceAndExitsRejected()
    {
        int exitCode = Run("[load] > ORIG > NONE x3 > TARG");

        Assert.Equal(CommandLineApp.Rejected, exitCode);
        Assert.Equal(["No recording of NONE with no costume at load 3 or earlier."], error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData("ORIG")]
    [InlineData("ORIG > non-SB x2 > TARG")]
    public void Chain_ThatCantBeSimulated_ExitsUsage(string chain)
    {
        Assert.Equal(CommandLineApp.Usage, Run(chain));
        Assert.NotEqual("", error.ToString());
        Assert.Equal("", output.ToString());
    }

    [Fact]
    public void Chain_TwoWaysToPrint_ExitsUsage() => Assert.Equal(CommandLineApp.Usage, Run("ORIG > TARG", "--json", "--full"));

    [Fact]
    public void Chain_FolderThatIsntThere_ExitsUnreadable() => Assert.Equal(
        CommandLineApp.Unreadable,
        CommandLineApp.Run(["chain", "ORIG > TARG", "--recordings", Path.Combine(folder.Path, "none"), "--catalog", Path.Combine(AppContext.BaseDirectory, "catalog")], output, error));
}
