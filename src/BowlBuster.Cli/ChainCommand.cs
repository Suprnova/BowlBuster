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
        Argument<string> chain = new("chain") { Description = "The chain as runners write it, in quotes: \"[load] > BB02 > B101 x3 > PT02\", or a shape such as \"BB02 > PT02 [target: 3rd or 4th]\". \"non-SB x34\" stands for fillers whose own landings don't matter." };
        Option<DirectoryInfo?> recordings = RecordingInputs.RecordingsOption();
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
            parsed.GetValue(recordings),
            RecordingInputs.Disc(parsed.GetValue(disc)),
            rules,
            parsed.GetValue(json) ? null : parsed.GetValue(full) ? Detail.Full : parsed.GetValue(hex) ? Detail.Hex : Detail.Brief,
            output,
            error)));
        return command;
    }

    private static int Run(string text, DirectoryInfo? named, DirectoryInfo? disc, RuleCatalog rules, Detail? detail, TextWriter output, TextWriter error)
    {
        PlatformProfile profile = PlatformProfile.XboxNtscU;
        if (Parse(text, rules.Vocabulary, error) is not { } chain) return CommandLineApp.Usage;

        return RecordingInputs.WithFolder(named, disc, rules.Vocabulary, error, (folder, recordings) =>
        {
            ChainSimulator simulator = new(profile, folder.Library, folder, disc is null ? null : new DiscLayers(disc.FullName, profile));
            IReadOnlyList<PhaseResult> phases = simulator.Simulate(chain, rules.Vocabulary.SceneOf);
            Classifier classifier = new(rules, profile);

            if (detail is { } wanted) new ChainView(profile, rules, classifier, wanted, output).Write(chain, phases, folder, recordings, disc);
            else output.WriteLine(JsonSerializer.Serialize(ChainOutput.Of(chain, phases, folder, rules, classifier), LandingResult.JsonOptions));

            return Report(phases, error);
        });
    }

    /// <summary>
    /// Reads a chain.
    /// </summary>
    /// <returns>The chain, or <see langword="null"/> after saying why on <paramref name="error"/> when it isn't one.</returns>
    public static Chain? Parse(string text, Vocabulary vocabulary, TextWriter error)
    {
        try
        {
            return Chain.Parse(text, vocabulary);
        }
        catch (FormatException exception)
        {
            error.WriteLine($"Not a chain: {exception.Message}");
            return null;
        }
    }

    /// <summary>
    /// Says why a chain wasn't simulated in full, if it wasn't.
    /// </summary>
    /// <returns>The exit code.</returns>
    public static int Report(IReadOnlyList<PhaseResult> phases, TextWriter error)
    {
        foreach (string problem in phases.SelectMany(static phase => Problems(phase)).Distinct()) error.WriteLine(problem);
        return phases.All(static phase => phase.Result.IsComplete) ? CommandLineApp.Success : CommandLineApp.Rejected;
    }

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
