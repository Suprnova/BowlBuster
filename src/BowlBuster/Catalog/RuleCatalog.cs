using BowlBuster.Platforms;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace BowlBuster.Catalog;

/// <summary>
/// The whole rule catalog: its vocabulary, its names and subtypes, its rules and its hypotheses, checked against each
/// other.
/// </summary>
public sealed class RuleCatalog
{
    private const string RulesFolder = "rules";
    private const string HypothesesFolder = "hypotheses";
    private const string TypesFile = "types.yaml";

    private RuleCatalog(Vocabulary vocabulary, CatalogNames names, IReadOnlyList<Rule> rules, IReadOnlyList<Hypothesis> hypotheses)
    {
        Vocabulary = vocabulary;
        Names = names;
        Rules = rules;
        Hypotheses = hypotheses;
    }

    /// <summary>
    /// The unknown reasons the classifier gives on its own, which the vocabulary must declare.
    /// </summary>
    public static IReadOnlyList<string> ClassifierReasons { get; } =
        ["no-rule", "partial-write", RuleReader.SuspectedCrash, "no-original-bytes", "volatile-original", "no-predicate", "unknown-region", "unnamed-field"];

    /// <summary>
    /// The effect kinds, unknown reasons and names the catalog uses.
    /// </summary>
    public Vocabulary Vocabulary { get; }

    /// <summary>
    /// The regions, types, subtypes, fields and conditions the rules name.
    /// </summary>
    public CatalogNames Names { get; }

    /// <summary>
    /// Every rule.
    /// </summary>
    public IReadOnlyList<Rule> Rules { get; }

    /// <summary>
    /// Every hypothesis.
    /// </summary>
    public IReadOnlyList<Hypothesis> Hypotheses { get; }

    /// <summary>
    /// Every outcome, with the rule it belongs to, in rule order.
    /// </summary>
    public IEnumerable<RuleOutcome> Outcomes => Rules.SelectMany(static rule => rule.Outcomes.Select(outcome => new RuleOutcome(rule, outcome)));

    /// <summary>
    /// The effect kinds the vocabulary declares and no outcome names.
    /// </summary>
    public IReadOnlyList<string> UnusedKinds => field ??=
        [.. Vocabulary.EffectKinds.Keys.Except(Rules.SelectMany(static rule => rule.Outcomes).SelectMany(static outcome => outcome.Effects).Select(static effect => effect.Kind))];

    /// <summary>
    /// The SHA-256 of everything in the catalog that can change a classification, as lower-case hexadecimal. It leaves
    /// out every text read by people only (reports, explanations, notes, ideas, bases, meanings and names) and where
    /// each file sits, so rewording or moving a file never changes it.
    /// </summary>
    public string Hash => field ??= ComputeHash();

    /// <summary>
    /// The SHA-256 of what decides which outcome applies to a field, as lower-case hexadecimal: the subtypes, what each
    /// rule claims, and its outcomes' order and conditions. It leaves out what an outcome says (its effects, crash,
    /// unknown, status and evidence) and the hypotheses' conditions, so while it is unchanged a landing's fields select
    /// the same rules and outcomes.
    /// </summary>
    public string MatchHash => field ??= ComputeMatchHash();

    /// <summary>
    /// Loads the catalog in a directory: <c>vocabulary.yaml</c>, <c>types.yaml</c> when there is one, every
    /// <c>rules/**/*.yaml</c> and every <c>hypotheses/*.yaml</c>.
    /// </summary>
    /// <param name="directory">The catalog's directory.</param>
    /// <param name="profile">The platform whose live layouts give the names the rules may use.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="CatalogLoadException">A file, or the catalog as a whole, has problems.</exception>
    public static RuleCatalog Load(string directory, PlatformProfile profile)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(profile);

        List<CatalogException> files = [];
        Vocabulary? vocabulary = Attempt(files, () => Vocabulary.Load(directory));
        CatalogNames names = new(profile);
        if (File.Exists(Path.Combine(directory, TypesFile)))
            names = Attempt(files, () => Read(directory, TypesFile, reader => names.WithSubtypes(reader, TypesFile))) ?? names;
        if (vocabulary is null || files.Count > 0) throw new CatalogLoadException(files);

        Rule[] rules = [.. Sources(directory, RulesFolder, SearchOption.AllDirectories)
            .SelectMany(source => Attempt(files, () => Read(directory, source, reader => Rule.ReadFile(reader, names, vocabulary, source))) ?? [])];
        Hypothesis[] hypotheses = [.. Sources(directory, HypothesesFolder, SearchOption.TopDirectoryOnly)
            .Select(source => Attempt(files, () => Read(directory, source, reader => Hypothesis.ReadFile(reader, names, source))))
            .OfType<Hypothesis>()];
        if (files.Count > 0) throw new CatalogLoadException(files);

        return Attempt(files, () => Create(vocabulary, names, rules, hypotheses, directory)) ?? throw new CatalogLoadException(files);
    }

    /// <summary>
    /// Puts read rules and hypotheses together into a catalog, checking what no single file can: that rule IDs are
    /// unique, that no two rules claim one field of one type and object, that a rule that inherits has a rule above it
    /// to inherit from, and that the vocabulary declares the unknown reasons the classifier gives.
    /// </summary>
    /// <param name="vocabulary">The vocabulary the rules were read with.</param>
    /// <param name="names">The names the rules and hypotheses were read with.</param>
    /// <param name="rules">The rules of every rule file.</param>
    /// <param name="hypotheses">The hypotheses.</param>
    /// <param name="source">What the catalog comes from, named by the exception when it has problems.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="CatalogException">The rules break the catalog's rules together.</exception>
    public static RuleCatalog Create(Vocabulary vocabulary, CatalogNames names, IEnumerable<Rule> rules, IEnumerable<Hypothesis> hypotheses, string source = "the catalog")
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(hypotheses);

        Rule[] all = [.. rules];
        List<string> problems = [.. ClassifierReasons.Where(reason => !vocabulary.UnknownReasons.ContainsKey(reason))
            .Select(static reason => $"The vocabulary doesn't declare '{reason}', an unknown reason the classifier gives.")];

        problems.AddRange(all.GroupBy(static rule => rule.Id).Where(static group => group.Count() > 1)
            .Select(static group => $"More than one rule has the ID '{group.Key}'."));

        var claims = all.SelectMany(static rule => Claims(rule).Select(field => (Rule: rule, Field: field))).ToArray();
        problems.AddRange(claims.GroupBy(static claim => (claim.Rule.Region, claim.Rule.Type.Name, claim.Rule.ObjectName, claim.Field))
            .Where(static group => group.Count() > 1)
            .Select(static group => $"Rules {string.Join(" and ", group.Select(static claim => $"'{claim.Rule.Id}'"))} all claim {Describe(group.Key.Field)} of {group.Key.Name}{(group.Key.ObjectName is { } name ? $" for {name}" : "")}."));

        problems.AddRange(claims.Where(claim => claim.Rule.Inherits && !HasRuleAbove(claim.Rule, claim.Field, all))
            .Select(static claim => $"Rule '{claim.Rule.Id}' inherits {Describe(claim.Field)}, but no rule above it claims it."));

        return problems.Count is 0 ? new(vocabulary, names, all, [.. hypotheses]) : throw new CatalogException(source, problems);
    }

    private static IEnumerable<string> Claims(Rule rule) => rule.Fields.Count is 0 ? [""] : rule.Fields;

    private static string Describe(string field) => field is "" ? "its landings" : $"'{field}'";

    private static bool HasRuleAbove(Rule rule, string field, IEnumerable<Rule> rules)
    {
        IReadOnlyList<string> above = [.. rule.Type.Chain.SkipLast(1)];
        bool Claimed(IEnumerable<string> types, string? objectName) => rules.Any(other => other.Region == rule.Region
            && types.Contains(other.Type.Name) && other.ObjectName == objectName && Claims(other).Contains(field));

        return rule.ObjectName is { } name ? Claimed(above, name) || Claimed(rule.Type.Chain, null) : Claimed(above, null);
    }

    private static T? Attempt<T>(List<CatalogException> problems, Func<T> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (CatalogException exception)
        {
            problems.Add(exception);
            return null;
        }
    }

    private static T Read<T>(string directory, string source, Func<TextReader, T> read)
    {
        using StreamReader reader = File.OpenText(Path.Combine(directory, source));
        return read(reader);
    }

    private static IEnumerable<string> Sources(string directory, string folder, SearchOption search)
    {
        string path = Path.Combine(directory, folder);
        return Directory.Exists(path)
            ? Directory.EnumerateFiles(path, "*.yaml", search).Order(StringComparer.Ordinal).Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
            : [];
    }

    private string ComputeHash()
    {
        JsonObject catalog = new()
        {
            ["effectKinds"] = Strings(Vocabulary.EffectKinds.Keys),
            ["unknownReasons"] = Strings(Vocabulary.UnknownReasons.Keys),
            ["subtypes"] = SubtypesNode(),
            ["rules"] = new JsonArray([.. Rules.OrderBy(static rule => rule.Id, StringComparer.Ordinal).Select(static rule => RuleNode(rule, OutcomeNode))]),
            ["hypotheses"] = new JsonArray([.. Hypotheses.OrderBy(static hypothesis => hypothesis.Id, StringComparer.Ordinal).Select(HypothesisNode)]),
        };
        return HashOf(catalog);
    }

    /// <remarks>
    /// The hypotheses' claims count because a claim on a subtype's field decides whether an unread subtype is an unknown.
    /// </remarks>
    private string ComputeMatchHash() => HashOf(new JsonObject
    {
        ["subtypes"] = SubtypesNode(),
        ["rules"] = new JsonArray([.. Rules.OrderBy(static rule => rule.Id, StringComparer.Ordinal).Select(static rule => RuleNode(rule, MatchNode))]),
        ["claims"] = Strings(Hypotheses.Select(static hypothesis => ClaimNode(hypothesis).ToJsonString()).Distinct()),
    });

    private static string HashOf(JsonObject node) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(node.ToJsonString())));

    private JsonArray SubtypesNode() => new([.. Names.Discriminators
        .OrderBy(static by => by.Region, StringComparer.Ordinal).ThenBy(static by => by.Type, StringComparer.Ordinal)
        .Select(static by => new JsonObject { ["region"] = by.Region, ["type"] = by.Type, ["by"] = by.Field, ["values"] = by.Values?.Name })]);

    private static JsonObject RuleNode(Rule rule, Func<Outcome, JsonObject> outcomeNode) => new()
    {
        ["id"] = rule.Id,
        ["region"] = rule.Region,
        ["type"] = rule.Type.Name,
        ["fields"] = Strings(rule.Fields),
        ["object"] = rule.ObjectName,
        ["covers"] = rule.Covers,
        ["shows"] = new JsonArray([.. rule.Shows.Select(static name => (JsonNode)name)]),
        ["inherits"] = rule.Inherits,
        ["outcomes"] = new JsonArray([.. rule.Outcomes.Select(outcomeNode)]),
    };

    private static JsonObject MatchNode(Outcome outcome) => new()
    {
        ["id"] = outcome.Id,
        ["when"] = WhenNode(outcome.When),
    };

    private static JsonObject ClaimNode(Hypothesis hypothesis) => new()
    {
        ["region"] = hypothesis.Region,
        ["type"] = hypothesis.Type.Name,
        ["fields"] = Strings(hypothesis.Fields),
    };

    private static JsonObject OutcomeNode(Outcome outcome) => new()
    {
        ["id"] = outcome.Id,
        ["when"] = WhenNode(outcome.When),
        ["effects"] = new JsonArray([.. outcome.Effects.Select(static effect => new JsonObject { ["kind"] = effect.Kind, ["at"] = effect.At?.ToString() })]),
        ["crash"] = WindowNode(outcome.Crash),
        ["unknown"] = outcome.Unknown,
        ["suspect"] = WindowNode(outcome.Suspect),
        ["status"] = outcome.Status?.ToString(),
        ["traced"] = outcome.Traced,
        ["evidence"] = Strings(outcome.Evidence.Select(Citation)),
    };

    private static JsonObject HypothesisNode(Hypothesis hypothesis) => new()
    {
        ["id"] = hypothesis.Id,
        ["region"] = hypothesis.Region,
        ["type"] = hypothesis.Type.Name,
        ["fields"] = Strings(hypothesis.Fields),
        ["object"] = hypothesis.ObjectName,
        ["when"] = WhenNode(hypothesis.When),
    };

    private static JsonObject WhenNode(IReadOnlyDictionary<string, IReadOnlyList<string>> when) =>
        new(when.OrderBy(static condition => condition.Key, StringComparer.Ordinal)
            .Select(static condition => KeyValuePair.Create<string, JsonNode?>(condition.Key, Strings(condition.Value))));

    private static JsonObject? WindowNode(CrashWindow? window) =>
        window is null ? null : new() { ["from"] = window.From.ToString(), ["by"] = window.By.ToString() };

    private static string Citation(Evidence evidence) => evidence switch
    {
        RunEvidence run => $"run {run.Run}",
        RecordingEvidence recording => $"recording {recording.Recording}",
        ExecutableEvidence exe => string.Create(CultureInfo.InvariantCulture, $"exe {exe.Platform} 0x{exe.Address:X}"),
        _ => throw new ArgumentOutOfRangeException(nameof(evidence)),
    };

    private static JsonArray Strings(IEnumerable<string> values) => [.. values.Order(StringComparer.Ordinal).Select(static value => (JsonNode)value)];
}

/// <summary>
/// An outcome of the catalog, with the rule it belongs to.
/// </summary>
/// <param name="Rule">The rule.</param>
/// <param name="Outcome">The outcome.</param>
public sealed record RuleOutcome(Rule Rule, Outcome Outcome);
