using BowlBuster.Catalog;

namespace BowlBuster.Tests.Catalog;

public class CatalogSchemaTests
{
    private const string Regenerate = "regenerate it with `dotnet run --project src/BowlBuster.Cli -- catalog schema catalog/schema`";

    private static readonly string Catalog = Path.Combine(AppContext.BaseDirectory, "catalog");

    [Fact]
    public void Generate_CommittedSchemas_AreCurrent()
    {
        IReadOnlyDictionary<string, string> generated = CatalogSchema.Generate();

        foreach ((string file, string json) in generated)
        {
            string path = Path.Combine(Catalog, "schema", file);
            Assert.True(File.Exists(path) && File.ReadAllText(path).ReplaceLineEndings("\n") == json, $"catalog/schema/{file} is out of date: {Regenerate}.");
        }
    }

    [Fact]
    public void Generate_CommittedSchemaFolder_HoldsOnlyGeneratedSchemas() =>
        Assert.Equal(
            CatalogSchema.Generate().Keys.Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(Path.Combine(Catalog, "schema")).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("vocabulary.yaml", "schema/vocabulary.schema.json")]
    [InlineData("types.yaml", "schema/types.schema.json")]
    public void Generate_RepositoryCatalogFile_NamesItsSchema(string file, string schema) =>
        Assert.Contains($"# yaml-language-server: $schema={schema}", File.ReadAllText(Path.Combine(Catalog, file)), StringComparison.Ordinal);

    [Fact]
    public void Generate_RuleOutcome_OffersTheStatusesTheReaderAccepts() =>
        Assert.Contains("\"observed\",\n", CatalogSchema.Generate()["rules.schema.json"], StringComparison.Ordinal);
}
