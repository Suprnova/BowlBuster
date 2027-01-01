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
        Option<int?> fillers = new("--fillers") { Description = "How many of the shortest chains to also choose the levels between the origin and the target for, checking each finished chain." };
        Option<string?> prefer = PlanText.PreferOption("--fillers");
        Option<DirectoryInfo?> recordings = RecordingInputs.RecordingsOption();
        Option<DirectoryInfo?> disc = RecordingInputs.DiscOption("to name assets from");
        Option<DirectoryInfo> catalog = CatalogCommand.CatalogOption();
        Option<bool> json = new("--json") { Description = "Print the result as JSON." };

        maxLoads.Validators.Add(static result =>
        {
            if (result.GetValueOrDefault<int>() < 1) result.AddError("--max-loads is at least 1.");
        });

        Command command = new("find", "Search for the chains whose target landing tests a hypothesis.") { hypotheses, maxLoads, fillers, prefer, recordings, disc, catalog, json };
        command.Validators.Add(result =>
        {
            if (result.GetValue(fillers) < 1) result.AddError("--fillers is at least 1.");
            if (result.GetValue(prefer) is not null && result.GetValue(fillers) is null) result.AddError("--prefer needs --fillers.");
        });
        command.SetAction(parsed => CatalogCommand.WithCatalog(parsed.GetRequiredValue(catalog), error, rules => Run(
            parsed.GetRequiredValue(hypotheses),
            parsed.GetValue(maxLoads),
            parsed.GetValue(fillers),
            parsed.GetValue(prefer),
            parsed.GetValue(recordings),
            RecordingInputs.Disc(parsed.GetValue(disc)),
            rules,
            parsed.GetValue(json),
            output,
            error)));
        return command;
    }

    private static int Run(string[] ids, int maxLoads, int? fillers, string? prefer, DirectoryInfo? named, DirectoryInfo? disc, RuleCatalog rules, bool json, TextWriter output, TextWriter error)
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
            ChainSimulator Simulator() => new(profile, folder.Library, folder, layers);
            Classifier classifier = new(rules, profile);
            LandingSearch search = new(profile, folder.Library, Simulator, classifier);
            FillerSearch fillerSearch = new(profile, folder.Library, Simulator, classifier);
            if (PlanText.Preferred(prefer, fillerSearch, rules.Vocabulary, error) is not { } preferred) return CommandLineApp.Usage;

            string[] targets = [.. search.Targets(hypotheses).Select(key => new LevelStep(rules.Vocabulary.ResolveLevel(key.Scene), key.Costumes).ToString())];
            if (search.Origins is [] || targets is [])
            {
                error.WriteLine(search.Origins is [] ? "No recorded load sets the sphere, so no chain can start." : "No level the hypotheses are about is recorded.");
                return CommandLineApp.Rejected;
            }

            IReadOnlyList<FoundChain> found = search.Find(hypotheses, maxLoads);
            IReadOnlyList<IReadOnlyList<FillerPlan>?> plans =
            [
                .. fillerSearch.Plan([.. found.Take(fillers ?? 0)], preferred),
                .. found.Skip(fillers ?? 0).Select(static _ => (IReadOnlyList<FillerPlan>?)null),
            ];

            if (json)
            {
                output.WriteLine(JsonSerializer.Serialize(FindOutput.Of(ids, maxLoads, search.Origins.Count, targets, found, plans, folder, rules), LandingResult.JsonOptions));
                return CommandLineApp.Success;
            }

            output.WriteLine($"hypotheses  {string.Join(", ", ids)}");
            RunInputs.Write(rules, folder, recordings, disc, output);
            output.WriteLine($"searched    {search.Origins.Count} origin(s) into {string.Join(", ", targets)}, up to {maxLoads} load(s) apart, on every phase");
            if (fillers is { } planned) output.WriteLine($"fillers     planned for the {Math.Min(planned, found.Count)} shortest chain(s)");
            Write(found, plans, rules.Vocabulary, new LandingView(profile, rules.Vocabulary, Detail.Brief), output);
            return CommandLineApp.Success;
        });
    }

    private static void Write(IReadOnlyList<FoundChain> found, IReadOnlyList<IReadOnlyList<FillerPlan>?> plans, Vocabulary vocabulary, LandingView view, TextWriter output)
    {
        output.WriteLine($"found       {(found is [] ? "no chain" : $"{found.Count} chain(s), shortest first")}");

        foreach ((FoundChain chain, IReadOnlyList<FillerPlan>? plan) in found.Zip(plans))
        {
            output.WriteLine();
            output.WriteLine($"{PlanText.Readable(chain.Chain, vocabulary)} · {chain.Chain.K} load(s)");
            foreach (FoundLanding landing in chain.Landings)
            {
                output.WriteLine($"  {PhaseSet.Ordinal(landing.Phase)}  {LandingView.Summary(landing.Classification)}");
                foreach (HypothesisMatch match in landing.Matches) output.WriteLine($"       {match.Hypothesis.Id}: {(match.Field is { } field ? view.Place(field) : "render path")}");
            }

            if (plan is not null) PlanText.Write(plan, vocabulary, output);
        }
    }
}
