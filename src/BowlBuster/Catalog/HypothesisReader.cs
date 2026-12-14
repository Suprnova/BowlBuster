using System.ComponentModel;

namespace BowlBuster.Catalog;

/// <summary>
/// Reads one hypothesis file and checks it: its ID, what it matches, its basis and how its result is settled.
/// </summary>
internal static class HypothesisReader
{
    private const string Match = "The match";

    internal static readonly Dictionary<string, HypothesisResult> Results = new()
    {
        ["open"] = HypothesisResult.Open,
        ["confirmed"] = HypothesisResult.Confirmed,
        ["ruled-out"] = HypothesisResult.RuledOut,
    };

    public static Hypothesis Read(TextReader reader, CatalogNames names, string source)
    {
        Document document = CatalogYaml.Read<Document>(reader, source);
        List<string> problems = [];

        string file = Path.GetFileNameWithoutExtension(source);
        if (!CatalogChecks.IsName(document.Id)) problems.Add("An ID is lower-case words of letters and digits joined by hyphens.");
        else if (document.Id != file) problems.Add($"The ID '{document.Id}' isn't the file's name, '{file}'.");

        MatchDocument match = document.Match ?? new();
        if (document.Match is null) problems.Add("It has no match.");
        CatalogType? type = CatalogChecks.FindType(match.Region, match.Type, Match, names, problems);
        string[] fields = type is null ? [] : CatalogChecks.ReadFields(match.Fields, match.Region!, type, Match, problems);
        if (match.Object is not null && string.IsNullOrWhiteSpace(match.Object)) problems.Add("The match's object is blank.");
        Dictionary<string, IReadOnlyList<string>> when = CatalogChecks.ReadWhen(match.When, match.Region, Match, names, problems);

        if (string.IsNullOrWhiteSpace(document.Idea)) problems.Add("It has no idea.");
        if (document.Basis is null or [] || document.Basis.Any(string.IsNullOrWhiteSpace))
            problems.Add("Its basis lists what the idea rests on: the sections of the design, readings and runs.");

        HypothesisResult? result = document.Result is not null && Results.TryGetValue(document.Result, out HypothesisResult read) ? read : null;
        if (result is null) problems.Add($"Its result is {string.Join(", ", Results.Keys)}.");

        List<Evidence> evidence = [];
        foreach (string? text in document.Evidence ?? [])
        {
            if (Evidence.TryParse(text ?? "", out Evidence? parsed) && parsed is RunEvidence or RecordingEvidence) evidence.Add(parsed);
            else problems.Add($"Evidence '{text}' isn't 'run <id>' or 'recording <id>'; readings of the executable go in its basis.");
        }

        if (result is HypothesisResult.Open && document.Evidence is { Count: > 0 })
            problems.Add("An open hypothesis cites no evidence; what it rests on goes in its basis.");
        if (result is HypothesisResult.Confirmed or HypothesisResult.RuledOut && document.Evidence is null or [])
            problems.Add("A settled hypothesis cites the run or recording that settled it.");

        return problems.Count is 0
            ? new Hypothesis(document.Id!, match.Region!, type!, fields, document.Idea!.Trim(), [.. document.Basis!.Select(static basis => basis!)], result!.Value)
            {
                ObjectName = match.Object,
                When = when,
                Evidence = evidence,
                Notes = document.Notes?.Trim(),
            }
            : throw new CatalogException(source, problems);
    }

    internal sealed class Document
    {
        [Description("The hypothesis's ID, which is its file's name.")]
        public string? Id { get; set; }

        [Description("The landings the hypothesis is about.")]
        public MatchDocument? Match { get; set; }

        [Description("What the landing might do, in plain English.")]
        public string? Idea { get; set; }

        [Description("The sections of the design, readings of the executable and runs the idea rests on.")]
        public List<string?>? Basis { get; set; }

        [Description("Whether a run has settled it.")]
        public string? Result { get; set; }

        [Description("The runs or recordings that settled it: run <id> or recording <id>. None while it's open.")]
        public List<string?>? Evidence { get; set; }

        [Description("Technical notes. Read by people only.")]
        public string? Notes { get; set; }
    }

    internal sealed class MatchDocument
    {
        [Description("The region of the blocks it is about.")]
        public string? Region { get; set; }

        [Description("The type or subtype it is about. Left out in a region of one layout.")]
        public string? Type { get; set; }

        [Description("The fields it is about; none in the render region.")]
        public List<string?>? Fields { get; set; }

        [Description("The exact asset name of the one object it is about.")]
        public string? Object { get; set; }

        [Description("Conditions a landing must also match, as in a rule's outcome. A scene is one: { scene: [TR01] }.")]
        public Dictionary<string, object?>? When { get; set; }
    }
}
