using BowlBuster.Catalog;
using BowlBuster.Platforms;
using System.CommandLine;
using System.Text.Json;

namespace BowlBuster.Cli;

/// <summary>
/// <c>bowlbuster catalog</c>: checks the rule catalog, prints its hash, and writes its schemas.
/// </summary>
internal static class CatalogCommand
{
    public static Command Build(TextWriter output, TextWriter error) => new("catalog", "Check the rule catalog, print its hash, and write its schemas.")
    {
        Validate(output, error),
        Hash(output, error),
        Schema(output),
    };

    internal static Option<DirectoryInfo> CatalogOption() => new("--catalog")
    {
        Description = "The catalog directory; else ./catalog, or the one beside the program.",
        DefaultValueFactory = static _ => new DirectoryInfo("catalog") is { Exists: true } here ? here : RecordingInputs.Beside("catalog") ?? new DirectoryInfo("catalog"),
    };

    private static Command Validate(TextWriter output, TextWriter error)
    {
        Option<DirectoryInfo> catalog = CatalogOption();
        Command command = new("validate", "Check every catalog file, then list the outcomes by status, the confirmed hypotheses and the unused effect kinds.") { catalog };
        command.SetAction(parsed => WithCatalog(parsed.GetRequiredValue(catalog), error, loaded => Describe(loaded, output)));
        return command;
    }

    private static Command Hash(TextWriter output, TextWriter error)
    {
        Option<DirectoryInfo> catalog = CatalogOption();
        Command command = new("hash", "Check the catalog and print its hash.") { catalog };
        command.SetAction(parsed => WithCatalog(parsed.GetRequiredValue(catalog), error, loaded => output.WriteLine(loaded.Hash)));
        return command;
    }

    private static Command Schema(TextWriter output)
    {
        Argument<DirectoryInfo> directory = new("directory") { Description = "Where to write the schemas, normally catalog/schema." };
        Command command = new("schema", "Write the JSON Schema of each kind of catalog file.") { directory };
        command.SetAction(parsed =>
        {
            DirectoryInfo target = parsed.GetRequiredValue(directory);
            CatalogSchema.Write(target.FullName);
            output.WriteLine($"Wrote {CatalogSchema.Generate().Count} schema(s) to {target.FullName}.");
            return CommandLineApp.Success;
        });
        return command;
    }

    internal static int WithCatalog(DirectoryInfo directory, TextWriter error, Func<RuleCatalog, int> use)
    {
        RuleCatalog catalog;
        try
        {
            catalog = RuleCatalog.Load(directory.FullName, PlatformProfile.XboxNtscU);
        }
        catch (CatalogLoadException exception)
        {
            error.WriteLine(exception.Message);
            return CommandLineApp.Rejected;
        }
        catch (IOException exception)
        {
            error.WriteLine($"Can't read the catalog: {exception.Message}");
            return CommandLineApp.Unreadable;
        }

        return use(catalog);
    }

    private static int WithCatalog(DirectoryInfo directory, TextWriter error, Action<RuleCatalog> use) => WithCatalog(directory, error, catalog =>
    {
        use(catalog);
        return CommandLineApp.Success;
    });

    private static void Describe(RuleCatalog catalog, TextWriter output)
    {
        RuleOutcome[] outcomes = [.. catalog.Outcomes];
        output.WriteLine($"Catalog {catalog.Hash}: {catalog.Rules.Count} rule(s), {outcomes.Length} outcome(s), {catalog.Hypotheses.Count} hypothesis(es).");

        OutcomeStatus?[] statuses = [.. Enum.GetValues<OutcomeStatus>().Cast<OutcomeStatus?>(), null];
        foreach (OutcomeStatus? status in statuses)
        {
            RuleOutcome[] withStatus = [.. outcomes.Where(pair => pair.Outcome.Status == status)];
            output.WriteLine($"{status?.ToString() ?? "No status"} ({withStatus.Length})");
            foreach ((Rule rule, Outcome outcome) in withStatus)
                output.WriteLine($"  {rule.Id} {outcome.Id}: {Claims(outcome)}");
        }

        Hypothesis[] confirmed = [.. catalog.Hypotheses.Where(static hypothesis => hypothesis.Result is HypothesisResult.Confirmed)];
        output.WriteLine($"Confirmed hypotheses a rule should carry ({confirmed.Length}){List(confirmed.Select(static hypothesis => hypothesis.Id))}");
        output.WriteLine($"Effect kinds no outcome names ({catalog.UnusedKinds.Count}){List(catalog.UnusedKinds)}");
    }

    private static string Claims(Outcome outcome)
    {
        IEnumerable<string> effects = outcome.Effects.Select(static effect => effect.At is { } at ? $"{effect.Kind} at {JsonNamingPolicy.CamelCase.ConvertName(at.ToString())}" : effect.Kind);
        string[] crash = outcome.Crash is null ? [] : ["crash"];
        string[] unknown = outcome.Unknown is { } reason ? [$"unknown: {reason}"] : [];
        return string.Join(", ", effects.Concat(crash).Concat(unknown));
    }

    private static string List(IEnumerable<string> items) => items.Any() ? $": {string.Join(", ", items)}" : "";
}
