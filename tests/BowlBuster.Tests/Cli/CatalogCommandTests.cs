using BowlBuster.Catalog;
using BowlBuster.Cli;
using BowlBuster.Platforms;

namespace BowlBuster.Tests.Cli;

public sealed class CatalogCommandTests : IDisposable
{
    private readonly StringWriter output = new();
    private readonly StringWriter error = new();

    public void Dispose()
    {
        output.Dispose();
        error.Dispose();
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Catalog", "Catalogs", name);

    private int Run(params string[] args) => CommandLineApp.Run(args, output, error);

    [Fact]
    public void Validate_ValidCatalog_ListsOutcomesByStatusAndUnusedKinds()
    {
        int exitCode = Run("catalog", "validate", "--catalog", Fixture("valid"));

        string text = output.ToString();
        Assert.Equal(CommandLineApp.Success, exitCode);
        Assert.Contains(": 2 rule(s), 3 outcome(s), 1 hypothesis(es).", text, StringComparison.Ordinal);
        Assert.Contains("Modelled (1)\n  live.counter.count zeroed: counter-expiry at event\n", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("No status (2)", text, StringComparison.Ordinal);
        Assert.Contains("Effect kinds no outcome names (2): none, events-ignored", text, StringComparison.Ordinal);
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void Validate_CatalogWithProblems_ExitsRejectedNamingEveryFile()
    {
        int exitCode = Run("catalog", "validate", "--catalog", Fixture("broken"));

        Assert.Equal(CommandLineApp.Rejected, exitCode);
        Assert.Contains("rules/live/CNTR.yaml has 1 problem(s)", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("hypotheses/counter-expiry-links.yaml has 1 problem(s)", error.ToString(), StringComparison.Ordinal);
        Assert.Equal("", output.ToString());
    }

    [Theory]
    [InlineData("validate")]
    [InlineData("hash")]
    public void Command_CatalogThatDoesNotExist_ExitsUnreadable(string command)
    {
        int exitCode = Run("catalog", command, "--catalog", Path.Combine(AppContext.BaseDirectory, "no-such-catalog"));

        Assert.Equal(CommandLineApp.Unreadable, exitCode);
        Assert.StartsWith("Can't read the catalog", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Hash_ValidCatalog_PrintsTheCatalogsHash()
    {
        int exitCode = Run("catalog", "hash", "--catalog", Fixture("valid"));

        Assert.Equal(CommandLineApp.Success, exitCode);
        Assert.Equal(RuleCatalog.Load(Fixture("valid"), PlatformProfile.XboxNtscU).Hash, output.ToString().Trim());
    }

    [Fact]
    public void Hash_CatalogWithProblems_ExitsRejected() =>
        Assert.Equal(CommandLineApp.Rejected, Run("catalog", "hash", "--catalog", Fixture("broken")));

    [Fact]
    public void Schema_NewDirectory_WritesEverySchema()
    {
        DirectoryInfo parent = Directory.CreateTempSubdirectory("bowlbuster-schema-");
        string target = Path.Combine(parent.FullName, "schema");

        int exitCode = Run("catalog", "schema", target);

        IReadOnlyDictionary<string, string> expected = CatalogSchema.Generate();
        Dictionary<string, string> written = Directory.EnumerateFiles(target).ToDictionary(static file => Path.GetFileName(file), File.ReadAllText);
        foreach (string file in written.Keys) File.Delete(Path.Combine(target, file));
        Directory.Delete(target);
        parent.Delete();
        Assert.Equal(CommandLineApp.Success, exitCode);
        Assert.Equal(expected.OrderBy(static pair => pair.Key, StringComparer.Ordinal), written.OrderBy(static pair => pair.Key, StringComparer.Ordinal));
    }
}
