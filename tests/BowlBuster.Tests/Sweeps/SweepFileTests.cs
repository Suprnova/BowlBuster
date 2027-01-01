using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Recordings;
using BowlBuster.Sweeps;

namespace BowlBuster.Tests.Sweeps;

public sealed class SweepFileTests : IDisposable
{
    private static readonly LoadKey Target = new("TARG", new Costumes(null, "Plain Patrick"));

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("bowlbuster-sweep-");

    public void Dispose() => folder.Delete(recursive: true);

    [Fact]
    public void PathOf_Costumes_AreInTheName() =>
        Assert.Equal(Path.Combine("sweep", "TARG-Plain-Patrick.bbsweep"), SweepFile.PathOf("sweep", Target));

    [Fact]
    public void Read_AWrittenFile_IsTheSame()
    {
        string path = SweepFile.PathOf(folder.FullName, Target);
        SweptOrigin origin = new(new LoadKey("ORIG", new Costumes("Mermaid Man", null)), 1, "loads");
        SweepHeader header = new(SweepFile.FormatVersion, Target, new SweepBasis("rules", "code", "disc"), "target", [origin]);
        StoredLanding?[] landings = [new(0x80123456, [0, 300]), null, new(0, [1]), null];

        SweepFile.Write(path, new SweptTarget(header, ["{}", "{\"rule\":\"a\"}"], [landings]));

        SweptTarget read = SweepFile.Read(path);
        Assert.Equal(header with { Origins = [] }, read.Header with { Origins = [] }, static (left, right) => left!.ToString() == right!.ToString());
        Assert.Equal([origin], read.Header.Origins);
        Assert.Equal(["{}", "{\"rule\":\"a\"}"], read.Rulings);
        Assert.Equal(landings.Select(static landing => landing?.Sphere), Assert.Single(read.Landings).Select(static landing => landing?.Sphere));
        Assert.Equal(landings.Select(static landing => landing?.Rulings), read.Landings[0].Select(static landing => landing?.Rulings));
        Assert.Equal([path], Directory.GetFiles(folder.FullName));
    }

    [Fact]
    public void ReadHeader_AnotherFormat_Throws()
    {
        string path = SweepFile.PathOf(folder.FullName, Target);
        SweepFile.Write(path, new SweptTarget(new SweepHeader(SweepFile.FormatVersion + 1, Target, new SweepBasis("", "", ""), "", []), [], []));

        Assert.Throws<InvalidDataException>(() => SweepFile.ReadHeader(path));
    }

    public static TheoryData<StoredRuling> Kinds =>
    [
        new StoredRuling { Rule = "render.bucket", Outcome = "culled" },
        new StoredRuling
        {
            Place = new StoredPlace { Region = "live", Type = "PLAT/Mechanism", ObjectName = "PLATFORM", Element = 2, Id = 0x1234, Name = "count", Offset = 0x10, Size = 4, Block = BlockKind.LiveObject, Caller = 0x1000 },
            Written = "zero", Write = "whole", Rule = "stopped", Unknown = new UnknownResult("no-original-bytes", new FieldKey("live", "PLAT", "count")),
            Conditions = new() { ["written"] = "zero", ["another"] = "no-original-bytes" },
        },
        new StoredRuling { Place = new StoredPlace { Size = 4, Block = BlockKind.AboveHeap }, Written = "zero", Write = "whole", Verdict = EngineVerdict.AboveHeap },
        new StoredRuling { Place = new StoredPlace { Size = 4, Block = BlockKind.Unknown, Caller = 7 }, Verdict = EngineVerdict.UnknownRegion, Unknown = new UnknownResult("unknown-region", new CallerKey(7)) },
    ];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FromJson_AWrittenRuling_IsTheSame(StoredRuling ruling)
    {
        ArgumentNullException.ThrowIfNull(ruling);
        StoredRuling read = StoredRuling.FromJson(ruling.ToJson());

        Assert.Equal(ruling.ToJson(), read.ToJson());
        Assert.Equal((ruling.Place, ruling.Unknown, ruling.Verdict, ruling.Outcome), (read.Place, read.Unknown, read.Verdict, read.Outcome));
        Assert.DoesNotContain('\n', ruling.ToJson());
    }
}
