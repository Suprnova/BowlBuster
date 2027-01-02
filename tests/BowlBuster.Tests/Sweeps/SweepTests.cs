using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Replay;
using BowlBuster.Simulation;
using BowlBuster.Sweeps;
using BowlBuster.Tests.Recordings;
using BowlBuster.Tests.Simulation;

namespace BowlBuster.Tests.Sweeps;

public sealed class SweepTests : IDisposable
{
    private const int PhaseCount = 4;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly SweepBasis Basis = new("rules", "code", "disc");
    private static readonly LoadKey FirstOrigin = new("ORIG", Costumes.None);
    private static readonly LoadKey SecondOrigin = new("ORI2", Costumes.None);
    private static readonly LoadKey TargetKey = new("TARG", Costumes.None);

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("bowlbuster-sweep-");
    private readonly Classifier classifier = new(RuleCatalog.Load(Path.Combine(AppContext.BaseDirectory, "catalog"), Platform), Platform);

    public void Dispose() => folder.Delete(recursive: true);

    private static ValidatedRecording Recorded(Scene scene, string run, int counter = 3) =>
        RecordingLibraryTests.Validated(new ScriptedGame(ScriptedScenes.OriginStart, run).Run(scene, counter).Recording);

    private static ValidatedRecording[] Recordings(params ValidatedRecording[] more) =>
    [
        RecordingLibraryTests.Validated(new ScriptedGame(ScriptedScenes.OriginStart, "a").Run(ScriptedScenes.Origin, 3).Run(ScriptedScenes.Target, 4).Recording),
        Recorded(ScriptedScenes.Origin with { Name = "ORI2" }, "b"),
        .. more,
    ];

    private Sweep Sweep(SweepBasis? basis = null, params ValidatedRecording[] more)
    {
        RecordingLibrary library = new(Recordings(more));
        return new Sweep(Platform, library, () => new ChainSimulator(Platform, library), classifier, basis ?? Basis, folder.FullName);
    }

    private SweptTarget Stored() => SweepFile.Read(SweepFile.PathOf(folder.FullName, TargetKey));

    private static IEnumerable<IReadOnlyList<string>?> Rulings(SweptTarget swept, int origin) =>
        swept.Landings[origin].Select(landing => landing is null ? null : (IReadOnlyList<string>)[.. landing.Rulings.Select(ruling => swept.Rulings[ruling])]);

    [Fact]
    public void Run_NothingStored_StoresEveryLandingAsSimulatingItAloneGivesIt()
    {
        Sweep sweep = Sweep();

        SweepProgress progress = sweep.Run(TargetKey, sweep.Origins, 3, 2);

        SweptTarget stored = Stored();
        ChainSimulator alone = new(Platform, new RecordingLibrary(Recordings()));
        Assert.Equal(new SweepProgress(2, 0), progress);
        Assert.Equal([SecondOrigin, FirstOrigin], stored.Header.Origins.Select(static origin => origin.Origin));
        foreach ((int index, SweptOrigin origin) in stored.Header.Origins.Index())
        {
            PhaseResult[] phases = [.. Enumerable.Range(1, 3).SelectMany(k => alone.SimulatePhases(
                new Chain(null, new LevelStep(origin.Origin.Scene), k is 1 ? [] : [new FillerStep(null, k - 1)], new LevelStep("TARG")), static scene => scene))];
            Assert.Equal(phases.Select(static phase => phase.Result.Loads[^1].Landing!.Sphere.Address), stored.Landings[index].Select(static landing => landing!.Sphere));
            Assert.Equal(
                phases.Select(phase => (IReadOnlyList<string>)[.. StoredRuling.Of(classifier.Classify(phase.Result.Loads[^1].Landing!, "TARG"), Platform).Select(static ruling => ruling.ToJson())]),
                Rulings(stored, index));
        }
    }

    [Fact]
    public void Run_AnyNumberOfThreads_StoresTheSame()
    {
        Sweep sweep = Sweep();
        sweep.Run(TargetKey, sweep.Origins, 6, 1);
        SweptTarget one = Stored();
        File.Delete(SweepFile.PathOf(folder.FullName, TargetKey));

        sweep.Run(TargetKey, sweep.Origins, 6, 4);

        Assert.Equal(one.Rulings, Stored().Rulings);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public void Run_StoredThatDeepOrDeeper_SimulatesNothing(int maxLoads)
    {
        Sweep().Run(TargetKey, Sweep().Origins, 3, 1);

        SweepProgress progress = Sweep().Run(TargetKey, Sweep().Origins, maxLoads, 1);

        Assert.Equal(new SweepProgress(0, 2), progress);
        Assert.All(Stored().Landings, static landings => Assert.Equal(3 * PhaseCount, landings.Count));
    }

    [Fact]
    public void Run_OneOriginDeeper_KeepsTheOther()
    {
        Sweep sweep = Sweep();
        sweep.Run(TargetKey, sweep.Origins, 2, 1);
        IReadOnlyList<string>?[] before = [.. Rulings(Stored(), 0)];

        SweepProgress progress = sweep.Run(TargetKey, [FirstOrigin], 4, 1);

        Assert.Equal(new SweepProgress(1, 1), progress);
        Assert.Equal([2, 4], Stored().Header.Origins.Select(static origin => origin.MaxLoads));
        Assert.Equal(before, Rulings(Stored(), 0));
    }

    [Fact]
    public void Run_AnOriginRecordedAgain_SimulatesItAlone()
    {
        Sweep().Run(TargetKey, Sweep().Origins, 2, 1);
        Sweep again = Sweep(null, Recorded(ScriptedScenes.Origin with { Name = "ORI2" }, "c"));

        Assert.Equal([FirstOrigin], again.Status(TargetKey).Current.Select(static origin => origin.Origin));
        Assert.Equal(new SweepProgress(1, 1), again.Run(TargetKey, again.Origins, 2, 1));
    }

    [Theory]
    [InlineData("other", "code", "disc", SweepChange.Rules)]
    [InlineData("rules", "other", "disc", SweepChange.Code)]
    [InlineData("rules", "code", "other", SweepChange.Disc)]
    public void Run_TheBasisChanged_SimulatesEverything(string rules, string code, string disc, SweepChange change)
    {
        Sweep().Run(TargetKey, Sweep().Origins, 2, 1);
        Sweep changed = Sweep(new SweepBasis(rules, code, disc));

        Assert.Equal([change], changed.Status(TargetKey).Changes);
        Assert.Equal(new SweepProgress(2, 0), changed.Run(TargetKey, changed.Origins, 2, 1));
        Assert.Empty(changed.Status(TargetKey).Changes);
    }

    [Fact]
    public void Status_TheTargetRecordedAgain_IsStale()
    {
        Sweep().Run(TargetKey, Sweep().Origins, 2, 1);

        SweepStatus status = Sweep(null, Recorded(ScriptedScenes.Target, "c", 4)).Status(TargetKey);

        Assert.Equal([SweepChange.Recordings], status.Changes);
        Assert.Empty(status.Current);
    }

    [Fact]
    public void Status_ADamagedFile_IsStale()
    {
        File.WriteAllText(SweepFile.PathOf(folder.FullName, TargetKey), "not a sweep");

        Assert.Equal([SweepChange.Format], Sweep().Status(TargetKey).Changes);
    }

    [Fact]
    public void Status_NothingStored_HasNoFile()
    {
        SweepStatus status = Sweep().Status(TargetKey);

        Assert.Null(status.Stored);
        Assert.Empty(status.Changes);
    }
}
