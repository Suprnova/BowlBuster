using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Discs;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Simulation;
using System.CommandLine;
using System.Text.Json;

namespace BowlBuster.Cli;

/// <summary>
/// <c>bowlbuster chain</c>: simulates a chain and classifies what every load of it writes.
/// </summary>
/// <remarks>
/// Exits 64 when the chain isn't one that can be simulated, 65 when a load has no recording or the heap runs out, and 66
/// when the recordings or the disc can't be read.
/// </remarks>
internal static class ChainCommand
{
    public static Command Build(TextWriter output, TextWriter error)
    {
        Argument<string> chain = new("chain") { Description = "The chain as runners write it, in quotes: \"[load] > BB02 > B101 x3 > PT02\", or a shape such as \"BB02 > PT02 [target: 3rd or 4th]\"." };
        Option<DirectoryInfo?> recordings = new("--recordings") { Description = $"The folder of recordings to simulate from; else {RecordingInputs.RecordingsVariable}." };
        Option<DirectoryInfo?> disc = RecordingInputs.DiscOption("to name assets from");
        Option<DirectoryInfo> catalog = CatalogCommand.CatalogOption();
        Option<bool> full = new("--full") { Description = "Also print each field's memory, rule, explanation and evidence." };
        Option<bool> hex = new("--hex") { Description = "Print values in hexadecimal only." };
        Option<bool> json = new("--json") { Description = "Print the result as JSON." };

        Command command = new("chain", "Simulate a chain and classify what every load of it writes.") { chain, recordings, disc, catalog, full, hex, json };
        command.Validators.Add(result =>
        {
            if (new[] { full, hex, json }.Count(result.GetValue) > 1) result.AddError("Give only one of --full, --hex and --json.");
        });
        command.SetAction(parsed => CatalogCommand.WithCatalog(parsed.GetRequiredValue(catalog), error, rules => Run(
            parsed.GetRequiredValue(chain),
            parsed.GetValue(recordings) ?? RecordingInputs.Named(RecordingInputs.RecordingsVariable),
            RecordingInputs.Disc(parsed.GetValue(disc)),
            rules,
            parsed.GetValue(json) ? null : parsed.GetValue(full) ? Detail.Full : parsed.GetValue(hex) ? Detail.Hex : Detail.Brief,
            output,
            error)));
        return command;
    }

    private static int Run(string text, DirectoryInfo? recordings, DirectoryInfo? disc, RuleCatalog rules, Detail? detail, TextWriter output, TextWriter error)
    {
        PlatformProfile profile = PlatformProfile.XboxNtscU;
        Chain chain;
        try
        {
            chain = Chain.Parse(text, rules.Vocabulary);
        }
        catch (FormatException exception)
        {
            error.WriteLine($"Not a chain: {exception.Message}");
            return CommandLineApp.Usage;
        }

        if (chain.Fillers.FirstOrDefault(static filler => filler.Level is null) is { } unnamed)
        {
            error.WriteLine($"'{unnamed}' names no level, and every load is simulated from its own recording: name each filler.");
            return CommandLineApp.Usage;
        }

        if (recordings is null)
        {
            error.WriteLine($"Name the folder of recordings with --recordings or {RecordingInputs.RecordingsVariable}.");
            return CommandLineApp.Usage;
        }

        if (new[] { recordings, disc }.FirstOrDefault(static directory => directory is { Exists: false }) is { } missing)
        {
            error.WriteLine($"{missing.FullName} isn't a directory.");
            return CommandLineApp.Unreadable;
        }

        RecordingFolder folder = RecordingFolder.Read(recordings.FullName, profile, rules.Vocabulary);
        ChainSimulator simulator = new(profile, folder.Library, folder, disc is null ? null : new DiscLayers(disc.FullName, profile));
        IReadOnlyList<PhaseResult> phases = Simulate(simulator, chain, rules.Vocabulary);
        Classifier classifier = new(rules, profile);

        if (detail is { } wanted) new ChainView(profile, rules, classifier, wanted, output).Write(chain, phases, folder, recordings, disc);
        else output.WriteLine(JsonSerializer.Serialize(ChainOutput.Of(chain, phases, folder, rules, classifier), LandingResult.JsonOptions));

        foreach (string problem in phases.SelectMany(static phase => Problems(phase)).Distinct()) error.WriteLine(problem);
        return phases.All(static phase => phase.Result.IsComplete) ? CommandLineApp.Success : CommandLineApp.Rejected;
    }

    private static IReadOnlyList<PhaseResult> Simulate(ChainSimulator simulator, Chain chain, Vocabulary vocabulary) => chain.Timing is { } timing
        ? [new PhaseResult(timing.Target.Phase, timing.Origin, simulator.Simulate(ChainPlan.From(chain, vocabulary.SceneOf)))]
        : simulator.SimulatePhases(chain, vocabulary.SceneOf);

    private static IEnumerable<string> Problems(PhaseResult phase) =>
    [
        .. phase.Result.Missing
            .GroupBy(static request => request.Key)
            .Select(static load => $"No recording of {load.Key.Scene}{(load.Key.Costumes.IsEmpty ? " with no costume" : $" in {load.Key.Costumes}")}{(load.Min(static request => request.Load?.Value) is { } latest ? $" at load {latest} or earlier" : "")}."),
        .. phase.Result.Exhausted is { } exhausted
            ? [$"With the target on the {PhaseSet.Ordinal(phase.TargetPhase)} load, the heap runs out at position {exhausted.Position}, op {exhausted.Op}."]
            : Array.Empty<string>(),
    ];
}
