using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Replay;
using BowlBuster.Search;
using BowlBuster.Simulation;
using BowlBuster.Sweeps;
using BowlBuster.Tests.Recordings;
using BowlBuster.Tests.Simulation;

namespace BowlBuster.Tests.Sweeps;

public sealed class SweepSearchTests : IDisposable
{
    private const string Rules = """
        region: render
        rules:
          - id: render.any
            outcomes:
              - { id: always, effects: [{ kind: counter-expiry, at: event }], status: modelled, report: r }
        """;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly LoadKey OriginKey = new("ORIG", Costumes.None);
    private static readonly LoadKey TargetKey = new("TARG", Costumes.None);

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("bowlbuster-sweep-");
    private readonly RecordingLibrary library = new([RecordingLibraryTests.Validated(
        new ScriptedGame(ScriptedScenes.OriginStart).Run(ScriptedScenes.Origin, 3).Run(ScriptedScenes.Target, 4).Recording)]);

    public void Dispose() => folder.Delete(recursive: true);

    private static RuleCatalog Catalog(string rules)
    {
        using StreamReader reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Catalog", "Catalogs", "valid", "vocabulary.yaml"));
        Vocabulary vocabulary = Vocabulary.Read(reader);
        CatalogNames names = new(Platform);
        return RuleCatalog.Create(vocabulary, names, Rule.ReadFile(new StringReader(rules), names, vocabulary, "rules.yaml"), []);
    }

    private ChainSimulator Simulator() => new(Platform, library);

    private void Store(int maxLoads, SweepBasis? basis = null) =>
        new Sweep(Platform, library, Simulator, new Classifier(Catalog(Rules), Platform), basis ?? new SweepBasis("", "", ""), folder.FullName).Run(TargetKey, [OriginKey], maxLoads, 1);

    private SweepFindings Find(SweepQuery query, string rules = Rules, int? maxLoads = null, int limit = 10) =>
        new SweepSearch(new StoredSweep(folder.FullName, Catalog(rules)), Platform, Simulator, new Classifier(Catalog(rules), Platform)).Find(query, [OriginKey], [TargetKey], maxLoads, limit);

    [Fact]
    public void Find_WhatEveryLandingDoes_FindsEveryLengthShortestFirst()
    {
        Store(3);

        SweepFindings found = Find(new SweepQuery { Effect = "counter-expiry" });

        Assert.Equal(3, found.Total);
        Assert.Equal(
            ["ORIG > TARG [target: 1st, 2nd, 3rd or 4th]", "ORIG > non-SB x1 > TARG [target: 1st, 2nd, 3rd or 4th]", "ORIG > non-SB x2 > TARG [target: 1st, 2nd, 3rd or 4th]"],
            found.Shortest.Select(static chain => chain.Chain.ToString()));
        Assert.Equal(new LandingMatch("render.any/always", null), Assert.Single(found.Shortest[0].Landings[0].Matches));
        Assert.Empty(found.Differing);
    }

    [Fact]
    public void Find_ALimitAndALength_CountsEveryChainWithinTheLength()
    {
        Store(5);

        SweepFindings found = Find(new SweepQuery { Rule = "render.any" }, maxLoads: 4, limit: 2);

        Assert.Equal(4, found.Total);
        Assert.Equal([1, 2], found.Shortest.Select(static chain => chain.Chain.K));
    }

    [Fact]
    public void Find_AnOutcomeThatNowSaysSomethingElse_FollowsTheCatalog()
    {
        Store(1);
        string crashes = Rules.Replace("status: modelled", "crash: event, status: observed, evidence: ['run r1']", StringComparison.Ordinal);
        SweepQuery query = new() { Effect = "counter-expiry", NoSuspectedCrash = true };

        Assert.Equal(1, Find(query).Total);
        Assert.Equal(0, Find(query, crashes).Total);
    }

    [Fact]
    public void Find_AStaleSweep_SaysWhichChainsDiffer()
    {
        Store(1);
        string renamed = Rules.Replace("id: always", "id: renamed", StringComparison.Ordinal);

        SweepFindings found = Find(new SweepQuery { Rule = "render.any" }, renamed);

        Assert.Equal("ORIG > TARG [target: 1st, 2nd, 3rd or 4th]", Assert.Single(found.Differing).ToString());
    }

    [Fact]
    public void Find_WithoutSimulating_SaysTheSameOfEveryLanding()
    {
        Store(6);
        RuleCatalog catalog = Catalog(Rules);
        SweepQuery[] queries = [new() { Rule = "render.any" }, new() { Written = "zero" }, new() { Written = "4.1f" }];
        LandingView view = new(Platform, catalog.Vocabulary, Detail.Brief);

        foreach (SweepQuery query in queries)
        {
            StoredFindings stored = new StoredSweep(folder.FullName, catalog).Find(query, [OriginKey], [TargetKey], null, 10);
            SweepFindings simulated = Find(query);

            Assert.NotEmpty(stored.Shortest);
            Assert.Equal(simulated.Total, stored.Total);
            Assert.Equal(simulated.Shortest.Select(static chain => chain.Chain.ToString()), stored.Shortest.Select(static chain => chain.Chain.ToString()));
            Assert.Equal(
                simulated.Shortest.SelectMany(static chain => chain.Landings).SelectMany(landing => landing.Matches
                    .Select(match => (landing.Phase, LandingView.Summary(landing.Classification), match.Name, match.Field is { } field ? view.Place(field) : null))),
                stored.Shortest.SelectMany(static chain => chain.Landings).SelectMany(static landing => landing.Matches
                    .Select(match => (landing.Phase, LandingView.Summary(landing.Rulings), match.Name, match.Place))));
        }
    }

    [Fact]
    public void Files_ByWhatTheyWereStoredWith_SayWhatChanged()
    {
        RuleCatalog catalog = Catalog(Rules);
        Store(1, new SweepBasis(catalog.MatchHash, SweepInputs.Build, ""));
        StoredSweep stored = new(folder.FullName, catalog);
        File.WriteAllText(Path.Combine(folder.FullName, "ZZZZ.bbsweep"), "damaged");

        Assert.Collection(
            stored.Files,
            static file => Assert.Equal((TargetKey, 0), (file.Header!.Target, file.Changes.Count)),
            static file => Assert.Equal((null, SweepChange.Format), (file.Header, Assert.Single(file.Changes))));
    }

    [Fact]
    public void Files_OfAnotherCatalogAndBuild_SayBothChanged()
    {
        Store(1);

        Assert.Equal([SweepChange.Rules, SweepChange.Code], Assert.Single(new StoredSweep(folder.FullName, Catalog(Rules)).Files).Changes);
    }

    [Fact]
    public void Unknowns_EveryLandingHasOne_CountsEachLandingOnceAndGivesTheShortestChain()
    {
        Store(3);

        string suspects = Rules.Replace("effects: [{ kind: counter-expiry, at: event }], status: modelled", "unknown: suspected-crash, suspect: event", StringComparison.Ordinal);
        IReadOnlyList<SweptUnknown> unknowns = new StoredSweep(folder.FullName, Catalog(suspects)).Unknowns([TargetKey]);

        SweptUnknown suspect = Assert.Single(unknowns, static unknown => unknown.Unknown.Reason is "suspected-crash");
        Assert.Equal(new OutcomeKey("render.any", "always"), suspect.Unknown.Key);
        Assert.Equal((12, "TARG", "ORIG > TARG [target: 1st]"), (suspect.Landings, suspect.FirstScene, suspect.Shortest.ToString()));
        Assert.All(unknowns, static unknown => Assert.InRange(unknown.Landings, 1, 12));
        Assert.Equal(unknowns.Select(static unknown => unknown.Landings).OrderDescending(), unknowns.Select(static unknown => unknown.Landings));
    }

    [Fact]
    public void Unknowns_WithTargetsInAnyOrder_GiveTheSameChains()
    {
        Store(1);
        LoadKey other = new("OTHR", Costumes.None);
        SweptTarget swept = SweepFile.Read(SweepFile.PathOf(folder.FullName, TargetKey));
        SweepFile.Write(SweepFile.PathOf(folder.FullName, other), swept with { Header = swept.Header with { Target = other } });
        StoredSweep stored = new(folder.FullName, Catalog(Rules));

        IReadOnlyList<SweptUnknown> unknowns = stored.Unknowns([TargetKey, other]);

        Assert.NotEmpty(unknowns);
        Assert.Equal(stored.Unknowns([other, TargetKey]).Select(static unknown => unknown.Shortest.ToString()), unknowns.Select(static unknown => unknown.Shortest.ToString()));
    }
}
