using BowlBuster.Chains;
using BowlBuster.Recordings;
using BowlBuster.Replay;
using BowlBuster.Simulation;
using BowlBuster.Sweeps;
using BowlBuster.Tests.Recordings;
using BowlBuster.Tests.Simulation;
using System.Reflection;
using System.Text;

namespace BowlBuster.Tests.Sweeps;

public sealed class SweepInputsTests : IDisposable
{
    private static readonly LoadKey OriginKey = new("ORIG", Costumes.None);

    private readonly DirectoryInfo disc = Directory.CreateTempSubdirectory("bowlbuster-disc-");

    public SweepInputsTests()
    {
        Write("B1/b101.HIP", 1);
        Write("B1/b101.HOP", 2);
    }

    public void Dispose() => disc.Delete(recursive: true);

    private void Write(string path, byte content)
    {
        string file = Path.Combine(disc.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, [content]);
    }

    private static ValidatedRecording Recorded(string run, int counter) =>
        RecordingLibraryTests.Validated(new ScriptedGame(ScriptedScenes.OriginStart, run).Run(ScriptedScenes.Origin, counter).Recording);

    [Fact]
    public void Build_Library_CarriesNoCommit() =>
        Assert.DoesNotContain('+', typeof(SweepInputs).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    [Fact]
    public void Build_LibrarySymbols_CarryNoCommit() =>
        Assert.DoesNotContain("raw.githubusercontent.com", File.ReadAllText(Path.ChangeExtension(typeof(SweepInputs).Assembly.Location, ".pdb"), Encoding.Latin1), StringComparison.Ordinal);

    [Fact]
    public void Disc_FileThatIsNoArchive_IsUnchanged()
    {
        string before = SweepInputs.Disc(disc.FullName);
        Write("default.xbe", 3);

        Assert.Equal(before, SweepInputs.Disc(disc.FullName));
    }

    [Theory]
    [InlineData("B1/b101.HOP", 9)]
    [InlineData("B2/b201.hip", 1)]
    public void Disc_ArchiveChangedOrAdded_Changes(string path, byte content)
    {
        string before = SweepInputs.Disc(disc.FullName);
        Write(path, content);

        Assert.NotEqual(before, SweepInputs.Disc(disc.FullName));
    }

    [Fact]
    public void Loads_RecordingsInAnotherOrder_IsUnchanged() => Assert.Equal(
        SweepInputs.Loads(new RecordingLibrary([Recorded("a", 3), Recorded("b", 3)]), OriginKey),
        SweepInputs.Loads(new RecordingLibrary([Recorded("b", 3), Recorded("a", 3)]), OriginKey));

    [Fact]
    public void Loads_AnotherRecordingOfTheKey_Changes() => Assert.NotEqual(
        SweepInputs.Loads(new RecordingLibrary([Recorded("a", 3)]), OriginKey),
        SweepInputs.Loads(new RecordingLibrary([Recorded("a", 3), Recorded("b", 3)]), OriginKey));

    [Fact]
    public void Loads_RecordingOfAnotherKey_IsUnchanged()
    {
        ValidatedRecording other = RecordingLibraryTests.Validated(
            new ScriptedGame(ScriptedScenes.OriginStart, "b").Run(ScriptedScenes.Origin with { Name = "ELSE" }, 3).Recording);

        Assert.Equal(
            SweepInputs.Loads(new RecordingLibrary([Recorded("a", 3)]), OriginKey),
            SweepInputs.Loads(new RecordingLibrary([Recorded("a", 3), other]), OriginKey));
    }
}
