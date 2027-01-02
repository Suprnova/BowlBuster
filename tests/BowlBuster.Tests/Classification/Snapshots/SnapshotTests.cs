using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Platforms;
using System.Text.Json;

namespace BowlBuster.Tests.Classification.Snapshots;

/// <summary>
/// Classifies recorded landings by the repository's rules and compares the typed results with the committed ones, so every
/// change in what the classifier says shows as a diff.
/// </summary>
public class SnapshotTests
{
    private const string Accept = "BOWLBUSTER_ACCEPT_SNAPSHOTS";

    private static readonly Lazy<RuleCatalog> Rules = new(static () => RuleCatalog.Load(Path.Combine(AppContext.BaseDirectory, "catalog"), PlatformProfile.XboxNtscU));

    public static TheoryData<string> Landings => [.. FixtureFiles.Names(FixtureFiles.Landings)];

    private static LandingFixture Read(string name) =>
        JsonSerializer.Deserialize<LandingFixture>(File.ReadAllText(FixtureFiles.In(FixtureFiles.Landings, name)), LandingFixture.Json)!;

    [Theory]
    [MemberData(nameof(Landings))]
    public void Classify_ARecordedLanding_GivesTheCommittedResult(string name)
    {
        LandingFixture fixture = Read(name);

        string result = JsonSerializer.Serialize(fixture.Classify(Rules.Value), LandingFixture.Json) + "\n";

        if (Environment.GetEnvironmentVariable(Accept) is "1") File.WriteAllText(FixtureFiles.In(FixtureFiles.Source().Results, name), result);
        else Assert.True(File.ReadAllText(FixtureFiles.In(FixtureFiles.Results, name)).ReplaceLineEndings("\n") == result,
            $"{name} is classified differently. If that is meant, run the tests with {Accept}=1 and review the diff.");
    }

    [Theory]
    [MemberData(nameof(Landings))]
    public void Results_OfARecordedLanding_HaveTheOutcomeTheyAreNamedFor(string name)
    {
        LandingResult result = JsonSerializer.Deserialize<LandingResult>(File.ReadAllText(FixtureFiles.In(FixtureFiles.Results, name)), LandingFixture.Json)!;

        Assert.Contains(name, FixtureFiles.Outcomes(result));
    }

    [Theory]
    [MemberData(nameof(Landings))]
    public void Fixture_OfARecordedLanding_HoldsFieldValuesAndNoBlock(string name)
    {
        LandingFixture fixture = Read(name);

        Assert.InRange(fixture.Values.Sum(static value => value.Bytes.Length / 2), 0, LandingFixture.MostBytes);
        Assert.All(fixture.Values, static value => Assert.InRange(value.Bytes.Length / 2, 1, LandingFixture.LongestValue));
    }

    [Fact]
    public void Results_EveryOne_HasItsLanding() =>
        Assert.Equal(FixtureFiles.Names(FixtureFiles.Landings), FixtureFiles.Names(FixtureFiles.Results));
}
