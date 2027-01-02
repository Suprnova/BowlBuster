using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Cli;
using BowlBuster.Sweeps;
using BowlBuster.Tests.Recordings;
using System.Text.Json.Nodes;
using static BowlBuster.Tests.Recordings.ScriptedScenes;

namespace BowlBuster.Tests.Cli;

public sealed class UnknownsCommandTests : IDisposable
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

    private int Run(params string[] command) => CommandLineApp.Run(
        [.. command, "--cache", cache.FullName, "--disc", disc.FullName, "--recordings", folder.Path, "--catalog", Path.Combine(AppContext.BaseDirectory, "catalog")], output, error);

    private static SweptUnknown Unknown(string reason, UnknownKey key, long landings, string scene) =>
        new(new UnknownResult(reason, key), landings, scene, new Chain(null, new LevelStep("ORIG"), [], new LevelStep(scene)));

    [Fact]
    public void Unknowns_BeforeASweep_IsRefused()
    {
        Assert.Equal(CommandLineApp.Rejected, Run("unknowns"));
        Assert.StartsWith("TARG: not swept.", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Unknowns_AfterASweep_ListsThemWithAChain()
    {
        Run("sweep", "--max-loads", "2");

        Assert.Equal(CommandLineApp.Success, Run("unknowns"));
        Assert.Matches(@"unknowns +\d+, .*first\r?\n\r?\n +\d+  [a-z-]+: .+\r?\n +ORIG > .*TARG \[target: ", output.ToString());
    }

    [Fact]
    public void Unknowns_AsJson_GivesEachItsCountAndScene()
    {
        Run("sweep", "--max-loads", "2");
        output.GetStringBuilder().Clear();

        Run("unknowns", "--json");

        JsonNode first = JsonNode.Parse(output.ToString())![0]!;
        Assert.Equal("TARG", first["firstScene"]!.GetValue<string>());
        Assert.InRange(first["landings"]!.GetValue<int>(), 1, 8);
    }

    [Fact]
    public void Yaml_AnyOrder_IsSortedByKeyWithoutCounts()
    {
        SweptUnknown[] unknowns =
        [
            Unknown("unnamed-field", new FieldKey("live", "PLAT", "+0x24"), 7, "GG02"),
            Unknown("suspected-crash", new OutcomeKey("a.rule", "zeroed"), 9, "B101"),
            Unknown("unknown-region", new CallerKey(0x1234), 8, "TR01"),
            Unknown("no-predicate", new PredicateKey("menu.role", "xbox"), 1, "TR01"),
        ];

        string yaml = UnknownsCommand.Yaml(unknowns);

        Assert.Equal(yaml, UnknownsCommand.Yaml(unknowns.Reverse()));
        Assert.StartsWith("# SPDX-FileCopyrightText", yaml, StringComparison.Ordinal);
        Assert.EndsWith("""

            - { caller: 0x1234, reason: unknown-region, scene: TR01 }
            - { predicate: menu.role, platform: xbox, reason: no-predicate, scene: TR01 }
            - { region: live, type: PLAT, field: "+0x24", reason: unnamed-field, scene: GG02 }
            - { rule: a.rule, outcome: zeroed, reason: suspected-crash, scene: B101 }

            """.ReplaceLineEndings("\n"), yaml, StringComparison.Ordinal);
    }
}
