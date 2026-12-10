namespace BowlBuster.Catalog;

/// <summary>
/// Reads one hypothesis file and checks it: its ID, what it matches, its basis and how its result is settled.
/// </summary>
internal static class HypothesisReader
{
    private const string Match = "The match";

    private static readonly Dictionary<string, HypothesisResult> Results = new()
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
        Dictionary<string, IReadOnlyList<string>> when = CatalogChecks.ReadWhen(match.When, Match, names, problems);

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
        public string? Id { get; set; }

        public MatchDocument? Match { get; set; }

        public string? Idea { get; set; }

        public List<string?>? Basis { get; set; }

        public string? Result { get; set; }

        public List<string?>? Evidence { get; set; }

        public string? Notes { get; set; }
    }

    internal sealed class MatchDocument
    {
        public string? Region { get; set; }

        public string? Type { get; set; }

        public List<string?>? Fields { get; set; }

        public string? Object { get; set; }

        public Dictionary<string, object?>? When { get; set; }
    }
}
