using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BowlBuster.Catalog;

/// <summary>
/// Reads one rule file and checks each rule on its own: its names, its totality, its evidence and its text.
/// </summary>
internal static partial class RuleReader
{
    private const string Render = CatalogChecks.Render;
    internal const string SuspectedCrash = "suspected-crash";
    private const string NoEffect = Effect.NoneKind;

    internal static readonly Dictionary<string, EffectTime> Times = Enum.GetValues<EffectTime>().ToDictionary(static time => Name(time));
    internal static readonly Dictionary<string, OutcomeStatus> Statuses = Enum.GetValues<OutcomeStatus>().ToDictionary(static status => Name(status));
    internal static readonly Dictionary<string, CrashStage> Stages = Enum.GetValues<CrashStage>().ToDictionary(static stage => Name(stage));

    internal static readonly HashSet<CrashWindow> Windows =
    [
        new(CrashStage.Play, CrashStage.Play),
        new(CrashStage.Play, CrashStage.Reset),
        new(CrashStage.Reset, CrashStage.Reset),
        new(CrashStage.Play, CrashStage.Leave),
        new(CrashStage.Reset, CrashStage.Leave),
        new(CrashStage.Exit, CrashStage.Exit),
    ];

    private static readonly string[] RenderPlaceholders = ["target", "block"];
    private static readonly string[] FieldPlaceholders = ["field", "value", "original", "block"];
    private static readonly string[] ObjectPlaceholders = ["object", .. FieldPlaceholders];

    public static List<Rule> Read(TextReader reader, CatalogNames names, Vocabulary vocabulary, string source)
    {
        FileDocument document = CatalogYaml.Read<FileDocument>(reader, source);
        List<string> problems = [];
        List<Rule> rules = [];

        CatalogType? type = CatalogChecks.FindType(document.Region, document.Type, "The file", names, problems);
        if (type is not null && document.Rules is null or [])
            problems.Add("The file has no rules.");

        if (type is not null)
        {
            Context context = new(names, vocabulary, document.Region!, type, problems);
            foreach (RuleDocument? rule in document.Rules ?? [])
                if (ReadRule(rule ?? new(), context) is { } read) rules.Add(read);

            foreach (string id in rules.GroupBy(static rule => rule.Id).Where(static group => group.Count() > 1).Select(static group => group.Key))
                problems.Add($"More than one rule has the ID '{id}'.");
        }

        return problems.Count is 0 ? rules : throw new CatalogException(source, problems);
    }

    private static Rule? ReadRule(RuleDocument document, Context context)
    {
        string where = $"Rule '{document.Id}'";
        List<string> problems = context.Problems;
        int before = problems.Count;

        if (document.Id is null || !RuleId().IsMatch(document.Id))
            problems.Add($"{where}: an ID is lower-case words of letters and digits, joined by hyphens and separated by dots.");

        string[] fields = CatalogChecks.ReadFields(document.Fields, context.Region, context.Type, where, problems);

        if (document.Object is not null && string.IsNullOrWhiteSpace(document.Object)) problems.Add($"{where}: the object is blank.");
        if (document.Otherwise is not (null or "inherit")) problems.Add($"{where}: 'otherwise' can only be 'inherit'.");

        ConditionValues? covered = null;
        if (document.Covers is not null && !(context.Names.Conditions.TryGetValue(document.Covers, out covered) && covered.All is not null))
            problems.Add($"{where}: it covers '{document.Covers}', which isn't a condition whose values can all be listed.");

        string[] shows = ReadShows(document.Shows, where, problems);
        string[] recorded = [.. document.Covers is { } cover ? [cover] : Array.Empty<string>(), .. shows];

        List<OutcomeDocument> outcomeDocuments = [.. (document.Outcomes ?? []).Select(static outcome => outcome ?? new())];
        if (outcomeDocuments.Count is 0) problems.Add($"{where}: it has no outcomes.");
        Outcome?[] outcomes = [.. outcomeDocuments.Select(outcome => ReadOutcome(outcome, $"{where}, outcome '{outcome.Id}'", recorded, context))];

        foreach (string id in outcomeDocuments.GroupBy(static outcome => outcome.Id).Where(static group => group.Count() > 1).Select(static group => group.Key ?? ""))
            problems.Add($"{where}: more than one outcome has the ID '{id}'.");
        int always = outcomeDocuments.FindIndex(static outcome => outcome.When is null);
        if (always >= 0 && always < outcomeDocuments.Count - 1)
            problems.Add($"{where}: outcome '{outcomeDocuments[always].Id}' always applies, so the outcomes after it are never reached.");

        if (covered?.All is { } all)
        {
            HashSet<string> mapped = [.. outcomes.OfType<Outcome>().SelectMany(outcome => outcome.When.GetValueOrDefault(document.Covers!) ?? [])];
            foreach (string value in all.Where(value => !mapped.Contains(value)))
                problems.Add($"{where}: it covers '{document.Covers}' but no outcome maps '{value}'.");
        }
        else if (document.Otherwise is null && outcomeDocuments.Count > 0 && always < 0)
            problems.Add($"{where}: a landing no outcome matches has no result: end with an outcome without 'when', cover a condition, or inherit.");

        return problems.Count == before
            ? new Rule(document.Id!, context.Region, context.Type, fields, [.. outcomes.OfType<Outcome>()])
            {
                ObjectName = document.Object,
                Covers = document.Covers,
                Shows = shows,
                Inherits = document.Otherwise is not null,
                Notes = document.Notes,
            }
            : null;
    }

    private static string[] ReadShows(List<string?>? written, string where, List<string> problems)
    {
        string?[] shows = [.. written ?? []];

        foreach (string? name in shows.Where(static name => !Predicates.All.Any(predicate => predicate.Name == name)))
            problems.Add($"{where}: it shows '{name}', which isn't a predicate.");
        foreach (string? name in shows.GroupBy(static name => name).Where(static group => group.Count() > 1).Select(static group => group.Key))
            problems.Add($"{where}: it shows '{name}' more than once.");

        return [.. shows.OfType<string>()];
    }

    private static Outcome? ReadOutcome(OutcomeDocument document, string where, IReadOnlyList<string> recorded, Context context)
    {
        List<string> problems = context.Problems;
        int before = problems.Count;

        if (!CatalogChecks.IsName(document.Id))
            problems.Add($"{where}: an ID is lower-case words of letters and digits joined by hyphens.");

        Dictionary<string, IReadOnlyList<string>> when = CatalogChecks.ReadWhen(document.When, context.Region, where, context.Names, problems);
        List<Effect> effects = [.. (document.Effects ?? []).Select(effect => ReadEffect(effect ?? new(), where, context)).OfType<Effect>()];
        if (effects.Count > 1 && effects.Any(static effect => effect.Kind is NoEffect))
            problems.Add($"{where}: 'none' can't sit beside other effects.");

        CrashWindow? crash = ReadWindow(document.Crash, "crash", where, problems);
        CrashWindow? suspect = ReadWindow(document.Suspect, "suspect", where, problems);

        if (document.Unknown is not null && !context.Vocabulary.UnknownReasons.ContainsKey(document.Unknown))
            problems.Add($"{where}: the vocabulary declares no unknown reason '{document.Unknown}'.");
        if (document.Unknown is SuspectedCrash != document.Suspect is not null)
            problems.Add($"{where}: a suspected crash, and only one, gives its window in 'suspect'.");
        if (document.Crash is not null && document.Unknown is SuspectedCrash)
            problems.Add($"{where}: a crash is either validated or suspected, not both.");

        bool claims = document.Effects is { Count: > 0 } || document.Crash is not null;
        if (!claims && document.Unknown is null)
            problems.Add($"{where}: it says nothing: give it effects, a crash or an unknown.");

        (OutcomeStatus? status, List<Evidence> evidence) = ReadEvidence(document, claims, where, context);
        CheckText(document, where, [.. when.Keys, .. recorded], context, problems);

        return problems.Count == before
            ? new Outcome(document.Id!)
            {
                When = when,
                Effects = effects,
                Crash = crash,
                Unknown = document.Unknown,
                Suspect = suspect,
                Status = status,
                Traced = document.Traced is not null,
                Evidence = evidence,
                Report = document.Report?.Trim(),
                Explanation = document.Explanation?.Trim(),
                Notes = document.Notes?.Trim(),
            }
            : null;
    }

    private static Effect? ReadEffect(EffectDocument document, string where, Context context)
    {
        int before = context.Problems.Count;
        EffectTime? at = null;

        if (document.Kind is null || !context.Vocabulary.EffectKinds.ContainsKey(document.Kind))
            context.Problems.Add($"{where}: the vocabulary declares no effect kind '{document.Kind}'.");
        if (document.Kind is NoEffect && document.At is not null)
            context.Problems.Add($"{where}: 'none' has no time.");
        else if (document.Kind is not NoEffect && (document.At is null || !Times.TryGetValue(document.At, out EffectTime time)))
            context.Problems.Add($"{where}: effect '{document.Kind}' needs 'at': {string.Join(", ", Times.Keys)}.");
        else if (document.At is not null)
            at = Times[document.At];

        return context.Problems.Count == before ? new Effect(document.Kind!, at) : null;
    }

    private static CrashWindow? ReadWindow(object? written, string key, string where, List<string> problems)
    {
        CrashWindow? window = written switch
        {
            null => null,
            "view" => CrashWindow.View,
            "event" => CrashWindow.Event,
            IDictionary<object, object?> { Count: 2 } range
                when range.TryGetValue("from", out object? from) && range.TryGetValue("by", out object? by)
                && Stages.TryGetValue(from as string ?? "", out CrashStage first) && Stages.TryGetValue(by as string ?? "", out CrashStage last)
                && Windows.Contains(new CrashWindow(first, last)) => new CrashWindow(first, last),
            _ => null,
        };

        if (written is not null && window is null)
            problems.Add($"{where}: '{key}' is 'view', 'event', or {{ from, by }} with from and by one of play-play, play-reset, reset-reset, play-leave, reset-leave or exit-exit.");
        return window;
    }

    private static (OutcomeStatus? Status, List<Evidence> Evidence) ReadEvidence(OutcomeDocument document, bool claims, string where, Context context)
    {
        List<string> problems = context.Problems;
        List<Evidence> evidence = [];
        foreach (string? text in document.Evidence ?? [])
        {
            if (!Evidence.TryParse(text ?? "", out Evidence? read))
                problems.Add($"{where}: evidence '{text}' isn't 'run <id>', 'recording <id>' or 'exe <platform> 0x<address>: <what it shows>'.");
            else if (read is ExecutableEvidence exe && !context.Names.Conditions[CatalogNames.Platform].Accepts(exe.Platform))
                problems.Add($"{where}: evidence '{text}' names no known platform.");
            else
                evidence.Add(read);
        }

        OutcomeStatus? status = document.Status is null ? null : Statuses.TryGetValue(document.Status, out OutcomeStatus parsed) ? parsed : null;
        if (document.Status is not null && status is null) problems.Add($"{where}: a status is observed, derived or modelled.");

        if (claims && document.Status is null) problems.Add($"{where}: an outcome that claims an effect or a crash needs a status.");
        if (!claims && document.Status is not null) problems.Add($"{where}: an outcome that claims no effect and no crash has no status.");
        if (!claims && document.Evidence is { Count: > 0 }) problems.Add($"{where}: an outcome that claims no effect and no crash cites no evidence.");

        OutcomeStatus supported = evidence.Any(static item => item is RunEvidence or RecordingEvidence) ? OutcomeStatus.Observed
            : evidence.Any(static item => item is ExecutableEvidence) ? OutcomeStatus.Derived
            : OutcomeStatus.Modelled;
        if (status is not null && status != supported)
            problems.Add($"{where}: its evidence supports '{Name(supported)}', not '{document.Status}'.");

        if (document.Traced is not (null or "full")) problems.Add($"{where}: 'traced' can only be 'full'.");
        if (document.Traced is not null && status is not OutcomeStatus.Derived)
            problems.Add($"{where}: only a derived outcome is traced.");
        if (document.Crash is not null && status is not OutcomeStatus.Observed && document.Traced is null)
            problems.Add($"{where}: a crash is rated only when a run or recording shows it, or reported as a suspect while a full trace backs it; otherwise write 'unknown: suspected-crash'.");

        return (status, evidence);
    }

    private static void CheckText(OutcomeDocument document, string where, IEnumerable<string> conditions, Context context, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(document.Report)) problems.Add($"{where}: it needs a report.");
        else if (document.Report.Trim().Contains('\n', StringComparison.Ordinal)) problems.Add($"{where}: a report is one line.");

        if (document.Explanation is not null && Address().IsMatch(document.Explanation))
            problems.Add($"{where}: an explanation is for runners, so it holds no address.");

        string[] placeholders = [.. context.Region is Render ? RenderPlaceholders : context.Region is "live" or "asset" ? ObjectPlaceholders : FieldPlaceholders, .. conditions.Distinct()];
        foreach ((string text, string name) in new[] { (document.Report, "report"), (document.Explanation, "explanation") }.Where(static pair => pair.Item1 is not null).Select(static pair => (pair.Item1!, pair.Item2)))
            foreach (string placeholder in Placeholder().Matches(text).Select(static match => match.Groups[1].Value).Where(placeholder => !placeholders.Contains(placeholder)).Distinct())
                problems.Add($"{where}: the {name}'s '{{{placeholder}}}' isn't one the region fills or a condition the outcome tests, covers or shows: {string.Join(", ", placeholders.Select(static known => $"{{{known}}}"))}.");
    }

    internal static string Name<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    [GeneratedRegex(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*(\.[a-z][a-z0-9]*(-[a-z0-9]+)*)*$")]
    private static partial Regex RuleId();

    [GeneratedRegex(@"\{([^{}]*)\}")]
    internal static partial Regex Placeholder();

    [GeneratedRegex(@"0x[0-9A-Fa-f]+")]
    private static partial Regex Address();

    private sealed record Context(CatalogNames Names, Vocabulary Vocabulary, string Region, CatalogType Type, List<string> Problems);

    internal sealed class FileDocument
    {
        [Description("The region of the blocks every rule in the file is for: live, render, walk, model and so on.")]
        public string? Region { get; set; }

        [Description("The type or subtype the rules are for, such as CNTR or PLAT/Mechanism. Left out in a region of one layout.")]
        public string? Type { get; set; }

        [Description("The file's rules.")]
        public List<RuleDocument?>? Rules { get; set; }
    }

    internal sealed class RuleDocument
    {
        [Description("The rule's ID: lower-case words joined by hyphens and separated by dots, such as live.counter.count.")]
        public string? Id { get; set; }

        [Description("The fields the rule claims; none in the render region.")]
        public List<string?>? Fields { get; set; }

        [Description("The exact asset name of the one object the rule is for. Left out for every object of the type.")]
        public string? Object { get; set; }

        [Description("A condition whose every value the outcomes map, which makes the rule total.")]
        public string? Covers { get; set; }

        [Description("Predicates every result of the rule records, which its report and explanation may show as placeholders.")]
        public List<string?>? Shows { get; set; }

        [Description("inherit: a landing no outcome matches goes to the next rule that claims the field.")]
        public string? Otherwise { get; set; }

        [Description("Technical notes on the rule. Read by people only.")]
        public string? Notes { get; set; }

        [Description("The outcomes, tried in order. The first whose conditions all match applies.")]
        public List<OutcomeDocument?>? Outcomes { get; set; }
    }

    internal sealed class OutcomeDocument
    {
        [Description("The outcome's ID within its rule: lower-case words joined by hyphens.")]
        public string? Id { get; set; }

        [Description("The conditions, each a value or a list of values; every one must match. Leave it out for an outcome that always applies.")]
        public Dictionary<string, object?>? When { get; set; }

        [Description("What the landing does, each an effect kind from the vocabulary and when it takes effect.")]
        public List<EffectDocument?>? Effects { get; set; }

        [Description("When the landing crashes the game: view, event, or { from, by }. Observed, or derived with a full trace.")]
        public object? Crash { get; set; }

        [Description("The unknown reason, from the vocabulary, why what the landing does isn't known.")]
        public string? Unknown { get; set; }

        [Description("When a suspected crash would happen, with unknown: suspected-crash: view, event, or { from, by }.")]
        public object? Suspect { get; set; }

        [Description("What backs the claim: observed (a run or recording), derived (a reading of the executable) or modelled.")]
        public string? Status { get; set; }

        [Description("full: the evidence cites every step from the written value to its result.")]
        public string? Traced { get; set; }

        [Description("run <id>, recording <id>, or exe <platform> 0x<address>: <what the code there shows>.")]
        public List<string?>? Evidence { get; set; }

        [Description("A one-line summary in plain English, with placeholders such as {object}.")]
        public string? Report { get; set; }

        [Description("A few plain-English sentences for a runner on what happens and why it matters. No addresses.")]
        public string? Explanation { get; set; }

        [Description("Technical notes: mechanism, trace steps, caveats, credit and runners' terms.")]
        public string? Notes { get; set; }
    }

    internal sealed class EffectDocument
    {
        [Description("The effect kind, from the vocabulary.")]
        public string? Kind { get; set; }

        [Description("When it takes effect. Not given for none.")]
        public string? At { get; set; }
    }
}
