using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Discs;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Search;
using BowlBuster.Simulation;
using BowlBuster.Sweeps;
using System.CommandLine;
using System.Text.Json;

namespace BowlBuster.Cli;

/// <summary>
/// <c>bowlbuster find</c>: searches for the chains whose target landing tests a hypothesis, by simulating them, or has an
/// effect, a rule, a field or an object, in the stored sweep, which it reads alone when no recordings are named.
/// </summary>
/// <remarks>
/// Finding none is an answer, and exits 0. Exits 64 when something searched for isn't in the catalog, 65 when the
/// recordings hold no origin or no level to search or the sweep lacks some of it, and 66 when an input can't be read.
/// </remarks>
internal static class FindCommand
{
    private const int DefaultMaxLoads = 150;

    public static Command Build(TextWriter output, TextWriter error)
    {
        Option<string[]> hypotheses = new("--hypothesis") { Description = "The hypothesis to find chains for, by its ID. Give it again for each of several." };
        Option<int?> maxLoads = new("--max-loads") { Description = $"The most loads from the origin to the target; else {DefaultMaxLoads} for a hypothesis, and as many as were swept for anything else." };
        Option<int?> fillers = new("--fillers") { Description = "How many of the shortest chains to also choose the levels between the origin and the target for, checking each finished chain." };
        Option<string?> prefer = PlanText.PreferOption("--fillers");
        SweepFind stored = new();
        Option<bool> json = new("--json") { Description = "Print the result as JSON." };

        maxLoads.Validators.Add(static result =>
        {
            if (result.GetValueOrDefault<int?>() < 1) result.AddError("--max-loads is at least 1.");
        });

        Command command = new("find", "Search for the chains whose target landing tests a hypothesis, or does something the stored sweep holds.") { hypotheses, maxLoads, fillers, prefer, json };
        stored.AddTo(command);
        command.Validators.Add(result =>
        {
            if (result.GetValue(fillers) < 1) result.AddError("--fillers is at least 1.");
            if (result.GetValue(prefer) is not null && result.GetValue(fillers) is null) result.AddError("--prefer needs --fillers.");

            bool byHypothesis = result.GetResult(hypotheses) is not null;
            if (byHypothesis && stored.Given(result) is [var given, ..]) result.AddError($"{given} searches the stored sweep, which --hypothesis doesn't.");
            if (!byHypothesis && !stored.IsAsked(result)) result.AddError("Name what to find, with --hypothesis, --effect, --rule, --field or --object.");
        });
        command.SetAction(parsed => parsed.GetResult(hypotheses) is null
            ? stored.Run(parsed, parsed.GetValue(maxLoads), parsed.GetValue(fillers), parsed.GetValue(prefer), parsed.GetValue(json), output, error)
            : CatalogCommand.WithCatalog(parsed.GetRequiredValue(stored.Inputs.Catalog), error, rules => Run(
            parsed.GetRequiredValue(hypotheses),
            parsed.GetValue(maxLoads) ?? DefaultMaxLoads,
            parsed.GetValue(fillers),
            parsed.GetValue(prefer),
            parsed.GetValue(stored.Inputs.Recordings),
            RecordingInputs.Disc(parsed.GetValue(stored.Inputs.Disc)),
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
        WriteChains(found, plans, vocabulary, view, output);
    }

    /// <summary>
    /// Prints chains, each with its landings, what of them matches, and its plans.
    /// </summary>
    public static void WriteChains(IReadOnlyList<FoundChain> found, IReadOnlyList<IReadOnlyList<FillerPlan>?> plans, Vocabulary vocabulary, LandingView view, TextWriter output)
    {
        foreach ((FoundChain chain, IReadOnlyList<FillerPlan>? plan) in found.Zip(plans))
        {
            WriteHead(chain.Chain, vocabulary, output);
            foreach (FoundLanding landing in chain.Landings)
                WriteLanding(landing.Phase, LandingView.Summary(landing.Classification), landing.Matches.Select(match => (match.Name, match.Field is { } field ? view.Place(field) : null)), output);

            if (plan is not null) PlanText.Write(plan, vocabulary, output);
        }
    }

    /// <summary>
    /// Prints chains as a sweep stored them, in the same words.
    /// </summary>
    public static void WriteChains(IReadOnlyList<StoredChain> found, Vocabulary vocabulary, TextWriter output)
    {
        foreach (StoredChain chain in found)
        {
            WriteHead(chain.Chain, vocabulary, output);
            foreach (StoredChainLanding landing in chain.Landings)
                WriteLanding(landing.Phase, LandingView.Summary(landing.Rulings), landing.Matches.Select(static match => (match.Name, match.Place)), output);
        }
    }

    private static void WriteHead(Chain chain, Vocabulary vocabulary, TextWriter output)
    {
        output.WriteLine();
        output.WriteLine($"{PlanText.Readable(chain, vocabulary)} · {chain.K} load(s)");
    }

    private static void WriteLanding(Phase phase, string summary, IEnumerable<(string Name, string? Place)> matches, TextWriter output)
    {
        output.WriteLine($"  {PhaseSet.Ordinal(phase)}  {summary}");
        foreach ((string name, string? place) in matches) output.WriteLine($"       {name}: {place ?? "render path"}");
    }
}
