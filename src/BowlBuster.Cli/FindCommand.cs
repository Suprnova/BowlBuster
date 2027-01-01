using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Discs;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Search;
using BowlBuster.Simulation;
using System.CommandLine;
using System.Text.Json;

namespace BowlBuster.Cli;

/// <summary>
/// <c>bowlbuster find</c>: searches for the chains whose target landing tests a hypothesis.
/// </summary>
/// <remarks>
/// Finding none is an answer, and exits 0. Exits 64 when a hypothesis isn't in the catalog, 65 when the recordings hold
/// no origin or no level to test it in, and 66 when the recordings or the disc can't be read.
/// </remarks>
internal static class FindCommand
{
    private const int DefaultMaxLoads = 150;

    public static Command Build(TextWriter output, TextWriter error)
    {
        Option<string[]> hypotheses = new("--hypothesis") { Description = "The hypothesis to find chains for, by its ID. Give it again for each of several.", Required = true };
        Option<int> maxLoads = new("--max-loads") { Description = "The most loads from the origin to the target.", DefaultValueFactory = static _ => DefaultMaxLoads };
        Option<DirectoryInfo?> recordings = RecordingInputs.RecordingsOption();
        Option<DirectoryInfo?> disc = RecordingInputs.DiscOption("to name assets from");
        Option<DirectoryInfo> catalog = CatalogCommand.CatalogOption();
        Option<bool> json = new("--json") { Description = "Print the result as JSON." };

        maxLoads.Validators.Add(static result =>
        {
            if (result.GetValueOrDefault<int>() < 1) result.AddError("--max-loads is at least 1.");
        });

        Command command = new("find", "Search for the chains whose target landing tests a hypothesis.") { hypotheses, maxLoads, recordings, disc, catalog, json };
        command.SetAction(parsed => CatalogCommand.WithCatalog(parsed.GetRequiredValue(catalog), error, rules => Run(
            parsed.GetRequiredValue(hypotheses),
            parsed.GetValue(maxLoads),
            parsed.GetValue(recordings),
            RecordingInputs.Disc(parsed.GetValue(disc)),
            rules,
            parsed.GetValue(json),
            output,
            error)));
        return command;
    }

    private static int Run(string[] ids, int maxLoads, DirectoryInfo? named, DirectoryInfo? disc, RuleCatalog rules, bool json, TextWriter output, TextWriter error)
    {
        PlatformProfile profile = PlatformProfile.XboxNtscU;
        Hypothesis[] hypotheses = [.. rules.Hypotheses.Where(hypothesis => ids.Contains(hypothesis.Id))];
        string[] unknown = [.. ids.Except(hypotheses.Select(static hypothesis => hypothesis.Id))];
        if (unknown is not [])
        {
            error.WriteLine($"Not in the catalog: {string.Join(", ", unknown)}.");
            return CommandLineApp.Usage;
        }

        return RecordingInputs.WithFolder(named, disc, rules.Vocabulary, error, (folder, recordings) =>
        {
            DiscLayers? layers = disc is null ? null : new(disc.FullName, profile);
            LandingSearch search = new(
                profile,
                folder.Library,
                () => new ChainSimulator(profile, folder.Library, folder, layers),
                new Classifier(rules, profile));
            string[] targets = [.. search.Targets(hypotheses).Select(key => new LevelStep(rules.Vocabulary.ResolveLevel(key.Scene), key.Costumes).ToString())];
            if (search.Origins is [] || targets is [])
            {
                error.WriteLine(search.Origins is [] ? "No recorded load sets the sphere, so no chain can start." : "No level the hypotheses are about is recorded.");
                return CommandLineApp.Rejected;
            }

            IReadOnlyList<FoundChain> found = [.. search.Find(hypotheses, maxLoads).Select(chain => chain with { Chain = Readable(chain.Chain, rules.Vocabulary) })];

            if (json)
            {
                output.WriteLine(JsonSerializer.Serialize(FindOutput.Of(ids, maxLoads, search.Origins.Count, targets, found, folder, rules), LandingResult.JsonOptions));
                return CommandLineApp.Success;
            }

            output.WriteLine($"hypotheses  {string.Join(", ", ids)}");
            RunInputs.Write(rules, folder, recordings, disc, output);
            output.WriteLine($"searched    {search.Origins.Count} origin(s) into {string.Join(", ", targets)}, up to {maxLoads} load(s) apart, on every phase");
            Write(found, new LandingView(profile, rules.Vocabulary, Detail.Brief), output);
            return CommandLineApp.Success;
        });
    }

    private static void Write(IReadOnlyList<FoundChain> found, LandingView view, TextWriter output)
    {
        output.WriteLine($"found       {(found is [] ? "no chain" : $"{found.Count} chain(s), shortest first")}");

        foreach (FoundChain chain in found)
        {
            output.WriteLine();
            output.WriteLine($"{chain.Chain} · {chain.Chain.K} load(s)");
            foreach (FoundLanding landing in chain.Landings)
            {
                output.WriteLine($"  {PhaseSet.Ordinal(landing.Phase)}  {LandingView.Summary(landing.Classification)}");
                foreach (HypothesisMatch match in landing.Matches) output.WriteLine($"       {match.Hypothesis.Id}: {(match.Field is { } field ? view.Place(field) : "render path")}");
            }
        }
    }

    private static Chain Readable(Chain chain, Vocabulary vocabulary) =>
        new(chain.Burns, Named(chain.Origin, vocabulary), chain.Fillers, Named(chain.Target, vocabulary), chain.TargetPhases);

    private static LevelStep Named(LevelStep step, Vocabulary vocabulary) => new(vocabulary.ResolveLevel(step.Level), step.Costumes);
}
