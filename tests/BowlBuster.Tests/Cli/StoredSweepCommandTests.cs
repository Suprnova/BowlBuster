using BowlBuster.Cli;
using BowlBuster.Tests.Recordings;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static BowlBuster.Tests.Recordings.ScriptedScenes;

namespace BowlBuster.Tests.Cli;

/// <summary>
/// The commands over a stored sweep with no recordings named.
/// </summary>
public sealed partial class StoredSweepCommandTests : IDisposable
{
    private readonly StringWriter output = new();
    private readonly StringWriter error = new();
    private readonly DirectoryInfo cache = Directory.CreateTempSubdirectory("bowlbuster-sweep-");
    private readonly DirectoryInfo disc = Directory.CreateTempSubdirectory("bowlbuster-disc-");
    private readonly ScriptedLibraryFolder folder = new ScriptedLibraryFolder()
        .Add("one", new ScriptedGame(OriginStart).Run(Origin, 3).Run(Target, 4));

    public StoredSweepCommandTests() => Environment.SetEnvironmentVariable(RecordingInputs.RecordingsVariable, null);

    public void Dispose()
    {
        output.Dispose();
        error.Dispose();
        folder.Dispose();
        cache.Delete(recursive: true);
        disc.Delete(recursive: true);
    }

    private static string Catalog => Path.Combine(AppContext.BaseDirectory, "catalog");

    private int Run(params string[] command) => CommandLineApp.Run([.. command, "--cache", cache.FullName, "--catalog", Catalog], output, error);

    private int RunRecorded(params string[] command) => Run([.. command, "--disc", disc.FullName, "--recordings", folder.Path]);

    private string Printed(Func<int> run)
    {
        output.GetStringBuilder().Clear();
        Assert.Equal(CommandLineApp.Success, run());
        return output.ToString();
    }

    [Theory]
    [InlineData("--written", "zero", "--rule", "render.bucket")]
    [InlineData("--rule", "render.bucket")]
    [InlineData("--rule", "render.bucket", "--limit", "1", "--max-loads", "2")]
    [InlineData("--rule", "render.bucket", "--no-unknowns")]
    public void Find_WithoutRecordings_PrintsTheChainsItPrintsWithThem(params string[] query)
    {
        RunRecorded("sweep", "--max-loads", "3");

        string recorded = Printed(() => RunRecorded(["find", .. query]));
        string alone = Printed(() => Run(["find", .. query]));

        Assert.Contains("recordings  none, so landings print as they were stored", alone, StringComparison.Ordinal);
        Assert.Equal(FromQuery().Match(recorded).Value, FromQuery().Match(alone).Value);
        Assert.Contains("found ", FromQuery().Match(alone).Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Find_WithoutRecordingsAsJson_GivesTheStoredRulings()
    {
        RunRecorded("sweep", "--max-loads", "2");

        JsonNode result = JsonNode.Parse(Printed(() => Run("find", "--rule", "render.bucket", "--json")))!;

        Assert.Null(result["recordings"]);
        JsonNode landing = result["chains"]![0]!["landings"]![0]!;
        Assert.Null(landing["landing"]);
        Assert.Equal("render.bucket", landing["stored"]![0]!["rule"]!.GetValue<string>());
    }

    [Fact]
    public void Unknowns_WithoutRecordings_ListsTheSame()
    {
        RunRecorded("sweep", "--max-loads", "2");

        Assert.Equal(Printed(() => RunRecorded("unknowns", "--json")), Printed(() => Run("unknowns", "--json")));
    }

    [Theory]
    [InlineData("--write needs recordings", "unknowns", "--write")]
    [InlineData("--fillers needs recordings", "find", "--rule", "render.bucket", "--fillers", "1")]
    [InlineData("Not swept as a target: ORIG.", "find", "--rule", "render.bucket", "--targets", "ORIG")]
    [InlineData("Name the extracted disc", "cache", "status")]
    [InlineData("Name the extracted disc", "sweep")]
    public void Run_WhatTheSweepAloneCantDo_SaysWhatIsMissing(string why, params string[] command)
    {
        RunRecorded("sweep", "--max-loads", "1");

        Assert.Equal(CommandLineApp.Usage, Run(command));
        Assert.StartsWith(why, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Find_ByHypothesisWithoutRecordings_SaysWhatIsMissing()
    {
        Assert.Equal(CommandLineApp.Usage, CommandLineApp.Run(["find", "--hypothesis", "platform-freeze", "--catalog", Catalog], output, error));
        Assert.StartsWith("Name the folder of recordings", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Find_InAnEmptyFolder_IsRefused()
    {
        Assert.Equal(CommandLineApp.Rejected, Run("find", "--rule", "render.bucket"));
        Assert.EndsWith("holds no sweep.", error.ToString().Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public void Find_BesideAFileItCantRead_IsRefusedUnlessStaleIsAllowed()
    {
        RunRecorded("sweep", "--max-loads", "1");
        File.WriteAllText(Path.Combine(cache.FullName, "OTHR.bbsweep"), "damaged");

        Assert.Equal(CommandLineApp.Rejected, Run("find", "--rule", "render.bucket"));
        Assert.StartsWith("OTHR.bbsweep: the file can't be read by this version.", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("stale       OTHR.bbsweep", Printed(() => Run("find", "--rule", "render.bucket", "--stale")), StringComparison.Ordinal);
    }

    [Fact]
    public void Beside_TheProgram_FindsOnlyADirectoryThatIsThere()
    {
        DirectoryInfo sweep = cache.CreateSubdirectory("sweep");

        Assert.Equal(sweep.FullName, RecordingInputs.Beside("sweep", cache.FullName)?.FullName);
        Assert.Null(RecordingInputs.Beside("catalog", cache.FullName));
    }

    [GeneratedRegex(@"^query .*", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex FromQuery();
}
