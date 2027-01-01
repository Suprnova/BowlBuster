using BowlBuster.Cli;
using BowlBuster.Tests.Recordings;
using static BowlBuster.Tests.Recordings.ScriptedScenes;

namespace BowlBuster.Tests.Cli;

public sealed class SweepCommandTests : IDisposable
{
    private readonly StringWriter output = new();
    private readonly StringWriter error = new();
    private readonly DirectoryInfo cache = Directory.CreateTempSubdirectory("bowlbuster-sweep-");
    private readonly DirectoryInfo disc = Directory.CreateTempSubdirectory("bowlbuster-disc-");
    private readonly ScriptedLibraryFolder folder = new ScriptedLibraryFolder()
        .Add("one", new ScriptedGame(OriginStart).Run(Origin, 3).Run(Target, 4));

    public void Dispose()
    {
        output.Dispose();
        error.Dispose();
        folder.Dispose();
        cache.Delete(recursive: true);
        disc.Delete(recursive: true);
    }

    private int Run(string[] command, string? into = null) => CommandLineApp.Run(
        [.. command, "--cache", into ?? cache.FullName, "--disc", disc.FullName, "--recordings", folder.Path, "--catalog", Path.Combine(AppContext.BaseDirectory, "catalog")], output, error);

    [Fact]
    public void Sweep_Twice_StoresThenKeeps()
    {
        int first = Run(["sweep", "--max-loads", "2"]);
        int second = Run(["sweep", "--max-loads", "2"]);

        Assert.Equal((CommandLineApp.Success, CommandLineApp.Success), (first, second));
        Assert.Matches(@"sweeping +1 origin\(s\) into 1 target\(s\), up to 2 load\(s\) apart", output.ToString());
        Assert.Matches(@"TARG +1 origin\(s\) in \d+ s, 0 kept", output.ToString());
        Assert.Matches(@"TARG +already stored", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void Status_BeforeAndAfterASweep_SaysWhatIsStored()
    {
        Run(["cache", "status"]);
        Run(["sweep", "--max-loads", "2"]);
        Run(["cache", "status"]);

        Assert.Matches(@"TARG +not swept", output.ToString());
        Assert.Matches(@"TARG +1 of 1 origin\(s\), up to 2 load\(s\)", output.ToString());
    }

    [Theory]
    [InlineData("--origins", "TARG", "Not recorded as an origin: TARG.")]
    [InlineData("--targets", "ORIG", "Not recorded as a target: ORIG.")]
    [InlineData("--max-loads", "0", "--max-loads is at least 1.")]
    [InlineData("--threads", "0", "--threads is at least 1.")]
    public void Sweep_ThatCantBeRun_SaysWhyAndExitsUsage(string option, string value, string why)
    {
        Assert.Equal(CommandLineApp.Usage, Run(["sweep", option, value]));
        Assert.StartsWith(why, error.ToString(), StringComparison.Ordinal);
        Assert.Empty(cache.GetFiles());
    }

    [Fact]
    public void Sweep_IntoNoFolder_ExitsUnreadable() =>
        Assert.Equal(CommandLineApp.Unreadable, Run(["sweep"], Path.Combine(cache.FullName, "missing")));
}
