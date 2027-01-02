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

    /// <summary>The most targets a problem names before it only counts them.</summary>
    private const int MostNamed = 5;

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

    public int Run(ParseResult parsed, int? maxLoads, int? fillers, string? prefer, bool json, TextWriter output, TextWriter error) => Inputs.WithSweep(parsed, error, read =>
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

        FillerSearch fillerSearch = new(PlatformProfile.XboxNtscU, read.Recorded.Library, read.Simulator, read.Classifier);
        if (SweepOptions.Chosen(parsed.GetValue(origins), read.Sweep.Origins, read.Rules.Vocabulary, "an origin", error) is not { } from
            || SweepOptions.Chosen(parsed.GetValue(targets), read.Sweep.Targets, read.Rules.Vocabulary, "a target", error) is not { } into
            || PlanText.Preferred(prefer, fillerSearch, read.Rules.Vocabulary, error) is not { } preferred)
            return CommandLineApp.Usage;

        SweepStatus[] stored = [.. into.Select(read.Sweep.Status)];
        string[] lacking = [.. Lacking(stored, from, maxLoads)];
        if (lacking is not [] && !parsed.GetValue(stale))
        {
            foreach (string problem in lacking) error.WriteLine(problem);
            error.WriteLine("Run sweep first, or search what is stored with --stale.");
            return CommandLineApp.Rejected;
        }

        LoadKey[] searched = [.. stored.Where(static status => status.Stored is not null).Select(static status => status.Target)];
        SweepFindings found = new SweepSearch(read.Folder.FullName, read.Rules, read.Simulator, read.Classifier)
            .Find(query, from, searched, maxLoads, Math.Max(parsed.GetValue(limit), fillers ?? 0));
        IReadOnlyList<IReadOnlyList<FillerPlan>?> plans =
        [
            .. fillerSearch.Plan([.. found.Shortest.Take(fillers ?? 0)], preferred),
            .. found.Shortest.Skip(fillers ?? 0).Select(static _ => (IReadOnlyList<FillerPlan>?)null),
        ];
        string[] differing = [.. found.Differing.Select(chain => PlanText.Readable(chain, read.Rules.Vocabulary).ToString())];

        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(
                new FindOutput.OfSweep(
                    query, maxLoads, [.. from.Select(CacheCommand.Name)], [.. searched.Select(CacheCommand.Name)], read.Rules.Hash, read.Recorded.RecordingIds, lacking, differing, found.Total,
                    [.. found.Shortest.Zip(plans, (chain, plan) => FindOutput.ChainOutput.Of(chain, plan, read.Rules.Vocabulary))]),
                LandingResult.JsonOptions));
            return CommandLineApp.Success;
        }

        read.Describe(output);
        output.WriteLine($"query       {Text(query)}");
        output.WriteLine($"searched    {from.Count} origin(s) into {searched.Length} target(s), {(maxLoads is { } most ? $"up to {most} load(s) apart" : "as far apart as they were swept")}, on every phase");
        foreach (string problem in lacking) output.WriteLine($"stale       {problem}");
        if (fillers is { } planned) output.WriteLine($"fillers     planned for the {Math.Min(planned, found.Shortest.Count)} shortest chain(s)");
        output.WriteLine($"found       {(found.Total is 0 ? "no chain" : $"{found.Total} chain(s){(found.Total > found.Shortest.Count ? $", of which the {found.Shortest.Count} shortest" : ", shortest first")}")}");
        foreach (string chain in differing) output.WriteLine($"differs     {chain} no longer lands as the sweep stored");
        FindCommand.WriteChains(found.Shortest, plans, read.Rules.Vocabulary, new LandingView(PlatformProfile.XboxNtscU, read.Rules.Vocabulary, Detail.Brief), output);
        return CommandLineApp.Success;
    });

    /// <summary>
    /// What of a search the sweep doesn't hold, or holds stale, each with the targets it is true of.
    /// </summary>
    private static IEnumerable<string> Lacking(IReadOnlyList<SweepStatus> stored, IReadOnlyList<LoadKey> origins, int? maxLoads)
    {
        HashSet<LoadKey> wanted = [.. origins];
        return stored
            .SelectMany(status => Problems(status).Select(problem => (Problem: problem, status.Target)))
            .GroupBy(static pair => pair.Problem, static pair => CacheCommand.Name(pair.Target))
            .Select(static group => $"{(group.Count() > MostNamed ? $"{group.Count()} targets" : string.Join(", ", group))}: {group.Key}.");

        IEnumerable<string> Problems(SweepStatus status)
        {
            if (status.Changes is not []) return status.Changes.Select(CacheCommand.Describe);
            if (status.Stored is null) return ["not swept"];

            SweptOrigin[] current = [.. status.Current.Where(origin => wanted.Contains(origin.Origin))];
            int shallow = current.Count(origin => origin.MaxLoads < maxLoads);
            return
            [
                .. current.Length < wanted.Count ? [$"{wanted.Count - current.Length} origin(s) not swept since they were recorded"] : Array.Empty<string>(),
                .. shallow > 0 ? [$"{shallow} origin(s) not swept as far as {maxLoads} load(s)"] : Array.Empty<string>(),
            ];
        }
    }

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
