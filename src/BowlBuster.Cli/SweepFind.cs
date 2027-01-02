using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Search;
using BowlBuster.Sweeps;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text.Json;

namespace BowlBuster.Cli;

/// <summary>
/// The side of <c>bowlbuster find</c> that searches the stored sweep.
/// </summary>
internal sealed class SweepFind
{
    private const int DefaultLimit = 20;

    private readonly Option<string?> effect = new("--effect") { Description = "The kind of effect to find, as the catalog names it." };
    private readonly Option<string?> rule = new("--rule") { Description = "The rule to find, by its ID, or one outcome of it: <rule>/<outcome>." };
    private readonly Option<string?> fieldName = new("--field") { Description = "The field to find writes to: <type>.<field>, with the catalog's names." };
    private readonly Option<string?> written = new("--written") { Description = "What is written there: zero, 4.1f or both." };
    private readonly Option<string?> objectName = new("--object") { Description = "The object to find writes to, by its asset's name." };
    private readonly Option<string?> origins = new("--origins") { Description = "The levels to start from, separated by commas; else every one swept." };
    private readonly Option<string?> targets = new("--targets") { Description = "The levels to land in, separated by commas; else every one swept." };
    private readonly Option<bool> noSuspectedCrash = new("--no-suspected-crash") { Description = "Leave out target landings that crash or may crash." };
    private readonly Option<bool> noUnknowns = new("--no-unknowns") { Description = "Leave out target landings that do something unknown, other than a suspected crash." };
    private readonly Option<int> limit = new("--limit") { Description = "How many of the shortest chains to print.", DefaultValueFactory = static _ => DefaultLimit };
    private readonly Option<bool> stale = new("--stale") { Description = "Search what is stored even where it is stale or incomplete." };

    public SweepFind() => SweepCommand.AtLeastOne(limit);

    /// <summary>
    /// The options that name what is read.
    /// </summary>
    public SweepOptions Inputs { get; } = new();

    private Option[] Own => [effect, rule, fieldName, written, objectName, origins, targets, noSuspectedCrash, noUnknowns, limit, stale];

    public void AddTo(Command command)
    {
        foreach (Option option in Own) command.Options.Add(option);
        Inputs.AddTo(command);
    }

    /// <summary>
    /// The options given that only this search takes.
    /// </summary>
    public IReadOnlyList<string> Given(CommandResult result) =>
        [.. Own.Where(option => result.GetResult(option) is { Implicit: false }).Select(static option => option.Name), .. Inputs.NamesCache(result) ? ["--cache"] : Array.Empty<string>()];

    /// <summary>
    /// Whether the command line names anything to find.
    /// </summary>
    public bool IsAsked(CommandResult result) => new[] { effect, rule, fieldName, objectName }.Any(option => result.GetResult(option) is not null);

    public int Run(ParseResult parsed, int? maxLoads, int? fillers, string? prefer, bool json, TextWriter output, TextWriter error) => Inputs.WithStored(parsed, error, read =>
    {
        SweepQuery query = new()
        {
            Effect = parsed.GetValue(effect),
            Rule = parsed.GetValue(rule),
            Field = parsed.GetValue(fieldName),
            Written = parsed.GetValue(written),
            ObjectName = parsed.GetValue(objectName),
            NoSuspectedCrash = parsed.GetValue(noSuspectedCrash),
            NoUnknowns = parsed.GetValue(noUnknowns),
        };
        if (query.Problems(read.Rules) is not [] and var problems)
        {
            foreach (string problem in problems) error.WriteLine(problem);
            return CommandLineApp.Usage;
        }

        if (read.Recorded is null && fillers is not null) return SweepOptions.NeedsRecordings("--fillers", error);

        string known = read.Recorded is null ? "swept" : "recorded";
        if (SweepOptions.Chosen(parsed.GetValue(origins), read.Origins, read.Rules.Vocabulary, $"{known} as an origin", error) is not { } from
            || SweepOptions.Chosen(parsed.GetValue(targets), read.Targets, read.Rules.Vocabulary, $"{known} as a target", error) is not { } into)
            return CommandLineApp.Usage;

        SweepStatus[] stored = [.. into.Select(read.Status)];
        IReadOnlyList<string> lacking = read.Lacking(stored, from, maxLoads);
        if (lacking is not [] && !parsed.GetValue(stale))
        {
            foreach (string problem in lacking) error.WriteLine(problem);
            error.WriteLine($"{read.Remedy}, or search what is stored with --stale.");
            return CommandLineApp.Rejected;
        }

        LoadKey[] searched = [.. stored.Where(static status => status.Stored is not null).Select(static status => status.Target)];
        int most = Math.Max(parsed.GetValue(limit), fillers ?? 0);
        if (read.Recorded is not { } recorded)
        {
            StoredFindings found = read.Stored.Find(query, from, searched, maxLoads, most);
            Print(found.Total, [], [.. found.Shortest.Select(chain => FindOutput.ChainOutput.Of(chain, read.Rules.Vocabulary))], () => FindCommand.WriteChains(found.Shortest, read.Rules.Vocabulary, output));
            return CommandLineApp.Success;
        }

        FillerSearch fillerSearch = new(PlatformProfile.XboxNtscU, recorded.Recorded.Library, recorded.Simulator, recorded.Classifier);
        if (PlanText.Preferred(prefer, fillerSearch, read.Rules.Vocabulary, error) is not { } preferred) return CommandLineApp.Usage;

        SweepFindings simulated = new SweepSearch(read.Stored, PlatformProfile.XboxNtscU, recorded.Simulator, recorded.Classifier).Find(query, from, searched, maxLoads, most);
        IReadOnlyList<IReadOnlyList<FillerPlan>?> plans =
        [
            .. fillerSearch.Plan([.. simulated.Shortest.Take(fillers ?? 0)], preferred),
            .. simulated.Shortest.Skip(fillers ?? 0).Select(static _ => (IReadOnlyList<FillerPlan>?)null),
        ];
        Print(
            simulated.Total,
            [.. simulated.Differing.Select(chain => PlanText.Readable(chain, read.Rules.Vocabulary).ToString())],
            [.. simulated.Shortest.Zip(plans, (chain, plan) => FindOutput.ChainOutput.Of(chain, plan, read.Rules.Vocabulary))],
            () => FindCommand.WriteChains(simulated.Shortest, plans, read.Rules.Vocabulary, new LandingView(PlatformProfile.XboxNtscU, read.Rules.Vocabulary, Detail.Brief), output));
        return CommandLineApp.Success;

        void Print(int total, IReadOnlyList<string> differing, IReadOnlyList<FindOutput.ChainOutput> chains, Action writeChains)
        {
            if (json)
            {
                output.WriteLine(JsonSerializer.Serialize(
                    new FindOutput.OfSweep(
                        query, maxLoads, [.. from.Select(CacheCommand.Name)], [.. searched.Select(CacheCommand.Name)], read.Rules.Hash, read.Recorded?.Recorded.RecordingIds, lacking, differing, total, chains),
                    LandingResult.JsonOptions));
                return;
            }

            read.Describe(output);
            output.WriteLine($"query       {Text(query)}");
            output.WriteLine($"searched    {from.Count} origin(s) into {searched.Length} target(s), {(maxLoads is { } farthest ? $"up to {farthest} load(s) apart" : "as far apart as they were swept")}, on every phase");
            foreach (string problem in lacking) output.WriteLine($"stale       {problem}");
            if (fillers is { } planned) output.WriteLine($"fillers     planned for the {Math.Min(planned, chains.Count)} shortest chain(s)");
            output.WriteLine($"found       {(total is 0 ? "no chain" : $"{total} chain(s){(total > chains.Count ? $", of which the {chains.Count} shortest" : ", shortest first")}")}");
            foreach (string chain in differing) output.WriteLine($"differs     {chain} no longer lands as the sweep stored");
            writeChains();
        }
    });

    private static string Text(SweepQuery query) => string.Join(", ", new[]
    {
        query.Effect is { } effect ? $"effect {effect}" : null,
        query.Rule is { } rule ? $"rule {rule}" : null,
        query.Field is { } field ? $"field {field}" : null,
        query.Written is { } written ? $"written {written}" : null,
        query.ObjectName is { } name ? $"object {name}" : null,
        query.NoSuspectedCrash ? "no crash or suspected crash" : null,
        query.NoUnknowns ? "no unknowns" : null,
    }.OfType<string>());
}
