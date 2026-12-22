using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Simulation;
using BowlBuster.Tests.Cli;
using BowlBuster.Tests.Recordings;
using System.Text.Json.Nodes;
using static BowlBuster.Tests.Recordings.ScriptedScenes;

namespace BowlBuster.Tests.Simulation;

public sealed class RecordingFolderTests : IDisposable
{
    private readonly ScriptedLibraryFolder folder = new();

    public void Dispose() => folder.Dispose();

    private RecordingFolder Read() => RecordingFolder.Read(folder.Path, PlatformProfile.XboxNtscU, Vocabulary.Empty);

    private static ScriptedGame Game(string run) => new(OriginStart, run);

    [Fact]
    public void Read_RecordingsAtAnyDepth_OffersTheLoadsOfAll()
    {
        folder.Add("first", Game("run-1").Run(Origin, 3)).Add("nested/second", Game("run-2").Run(Filler, 3));

        RecordingFolder read = Read();

        Assert.Equal(["run-1", "run-2"], read.RecordingIds);
        Assert.Equal("run-1", Assert.Single(read.Library.Find(new LoadKey("ORIG", Costumes.None))).RecordingId);
        Assert.Equal("run-2", Assert.Single(read.Library.Find(new LoadKey("FILL", Costumes.None))).RecordingId);
        Assert.Empty(read.LeftOut);
    }

    [Fact]
    public void Read_IncompleteRecording_IsLeftOut()
    {
        folder.Add("cut-short", Game("run-1").Run(Origin, 3), complete: false);

        Assert.Equal(LeftOutReason.Unreadable, Assert.Single(Read().LeftOut).Reason);
    }

    [Fact]
    public void Read_RecordingWithNoHeapRequests_IsLeftOut()
    {
        folder.Add("no-heap", Game("run-1").Run(new Scene("NONE", []), 3));

        Assert.Equal(LeftOutReason.NoHeapLog, Assert.Single(Read().LeftOut).Reason);
    }

    [Fact]
    public void Read_RecordingThatBootsIntoAnotherScene_IsLeftOut()
    {
        folder.Add("modded", Game("run-1").Run(Origin, 1).Run(Filler, 2));

        LeftOutRecording leftOut = Assert.Single(Read().LeftOut);

        Assert.Equal((LeftOutReason.OtherDisc, "its disc boots into ORIG"), (leftOut.Reason, leftOut.Detail));
    }

    [Fact]
    public void Read_RecordingReplayRejects_IsLeftOut()
    {
        folder.Add("wrong", Game("run-1").Run(Origin, 3), changeEvent: static line =>
        {
            if (line["event"]?.GetValue<string>() is "alloc" && line["heap"]?.GetValue<int>() is 0) line["address"] = line["address"]!.GetValue<uint>() + 16;
            return line;
        });

        Assert.Equal(LeftOutReason.Rejected, Assert.Single(Read().LeftOut).Reason);
    }

    [Fact]
    public void Read_TwoRecordingsWithOneId_UsesTheFirstByPath()
    {
        folder.Add("b", Game("run-1").Run(Filler, 3)).Add("a", Game("run-1").Run(Origin, 3));

        RecordingFolder read = Read();

        Assert.NotEmpty(read.Library.Find(new LoadKey("ORIG", Costumes.None)));
        LeftOutRecording leftOut = Assert.Single(read.LeftOut);
        Assert.Equal((LeftOutReason.Duplicate, "b"), (leftOut.Reason, Path.GetFileName(leftOut.Path)));
    }

    [Fact]
    public void Find_ACaptureTwice_ReadsItOnce()
    {
        folder.Add("captured", Game("run-1").Run(Origin, 3).Run(Target, 4, capture: "target-cutoff"));
        RecordingFolder read = Read();

        ILoadCapture? first = read.Find("run-1", "target-cutoff");

        Assert.NotNull(first);
        Assert.Same(first, read.Find("run-1", "target-cutoff"));
    }

    [Theory]
    [InlineData("run-1", "another-cutoff")]
    [InlineData("run-2", "target-cutoff")]
    public void Find_ACaptureNoRecordingHas_IsNull(string recording, string capture)
    {
        folder.Add("captured", Game("run-1").Run(Origin, 3).Run(Target, 4, capture: "target-cutoff"));

        Assert.Null(Read().Find(recording, capture));
    }
}
