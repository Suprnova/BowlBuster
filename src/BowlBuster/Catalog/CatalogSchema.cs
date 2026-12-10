using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace BowlBuster.Catalog;

/// <summary>
/// The JSON Schemas of the catalog's files, generated from the shapes the catalog reads them in. An editor that knows a
/// file's schema completes its keys and closed values and flags an unknown key as it is typed; the catalog's own checks
/// still decide whether the file is valid.
/// </summary>
public static class CatalogSchema
{
    private const string Draft = "https://json-schema.org/draft/2020-12/schema";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Default)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly JsonSerializerOptions Output = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly JsonSchemaExporterOptions Exporter = new() { TreatNullObliviousAsNonNullable = true, TransformSchemaNode = Transform };

    private static readonly Dictionary<(Type Document, string Key), Func<JsonObject>> Specials = new()
    {
        [(typeof(RuleReader.EffectDocument), "at")] = static () => OneOf(RuleReader.Times.Keys),
        [(typeof(RuleReader.OutcomeDocument), "status")] = static () => OneOf(RuleReader.Statuses.Keys),
        [(typeof(RuleReader.OutcomeDocument), "traced")] = static () => OneOf(["full"]),
        [(typeof(RuleReader.OutcomeDocument), "crash")] = Window,
        [(typeof(RuleReader.OutcomeDocument), "suspect")] = Window,
        [(typeof(RuleReader.OutcomeDocument), "when")] = When,
        [(typeof(HypothesisReader.MatchDocument), "when")] = When,
        [(typeof(RuleReader.RuleDocument), "otherwise")] = static () => OneOf(["inherit"]),
        [(typeof(HypothesisReader.Document), "result")] = static () => OneOf(HypothesisReader.Results.Keys),
    };

    private static readonly (string File, Type Document, string Title)[] Documents =
    [
        ("vocabulary.schema.json", typeof(VocabularyDocument), "vocabulary.yaml: names, effect kinds and unknown reasons"),
        ("types.schema.json", typeof(Dictionary<string, Dictionary<string, TypesReader.Entry?>?>), "types.yaml: the discriminator of each type, keyed by region and type"),
        ("rules.schema.json", typeof(RuleReader.FileDocument), "A rule file: the rules for one type of one region"),
        ("hypothesis.schema.json", typeof(HypothesisReader.Document), "A hypothesis: an idea about some fields that no run has settled"),
    ];

    /// <summary>
    /// Generates every schema.
    /// </summary>
    /// <returns>Each schema's JSON, keyed by its file name, such as <c>rules.schema.json</c>.</returns>
    public static IReadOnlyDictionary<string, string> Generate() =>
        Documents.ToDictionary(static document => document.File, static document => Schema(document.Document, document.Title).ToJsonString(Output) + "\n");

    /// <summary>
    /// Writes every schema into a directory, replacing files of the same names.
    /// </summary>
    /// <param name="directory">The directory, created if it doesn't exist.</param>
    public static void Write(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach ((string file, string json) in Generate())
            File.WriteAllText(Path.Combine(directory, file), json);
    }

    private static JsonObject Schema(Type document, string title)
    {
        JsonObject schema = (JsonObject)Options.GetJsonSchemaAsNode(document, Exporter);
        schema.Insert(0, "$schema", Draft);
        schema.Insert(1, "title", title);
        return schema;
    }

    private static JsonNode Transform(JsonSchemaExporterContext context, JsonNode schema)
    {
        if (context.PropertyInfo is not { } property) return schema;

        JsonObject described = Special(property) ?? schema as JsonObject ?? [];
        if (described["type"] is JsonArray types && types.Count is 2)
            described["type"] = types.Single(static type => type?.GetValue<string>() is not "null")!.DeepClone();
        if (property.AttributeProvider?.GetCustomAttributes(typeof(DescriptionAttribute), false) is [DescriptionAttribute description, ..])
            described.Insert(0, "description", description.Description);
        return described;
    }

    private static JsonObject? Special(JsonPropertyInfo property) =>
        Specials.TryGetValue((property.DeclaringType, property.Name), out Func<JsonObject>? make) ? make() : null;

    private static JsonObject OneOf(IEnumerable<string> values) => new() { ["enum"] = new JsonArray([.. values.Select(static value => (JsonNode)value)]) };

    private static JsonObject Window() => new()
    {
        ["anyOf"] = new JsonArray(
            OneOf(["view", "event"]),
            new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["from"] = OneOf(RuleReader.Windows.Select(static window => RuleReader.Name(window.From)).Distinct()),
                    ["by"] = OneOf(RuleReader.Windows.Select(static window => RuleReader.Name(window.By)).Distinct()),
                },
                ["required"] = new JsonArray("from", "by"),
                ["additionalProperties"] = false,
            }),
    };

    private static JsonObject When() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = new JsonObject
        {
            ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "string" }, new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } }),
        },
    };
}
