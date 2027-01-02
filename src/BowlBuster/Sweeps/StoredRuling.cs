using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Search;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BowlBuster.Sweeps;

/// <summary>
/// What a landing does to one field or to the render path, as a sweep stores it: which field, and which rule and outcome
/// apply. What the outcome says (its effects, crash and status) is the catalog's to give, so changing it changes no
/// stored ruling. Addresses and original bytes are left out, since simulating the landing again gives them.
/// </summary>
public sealed record StoredRuling
{
    private static readonly JsonSerializerOptions Options = new(LandingResult.JsonOptions) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The field, or <see langword="null"/> for the render path.</summary>
    public StoredPlace? Place { get; init; }

    /// <summary>Which value the landing writes, as the <c>written</c> condition gives it; <see langword="null"/> for the render path.</summary>
    public string? Written { get; init; }

    /// <summary>How much of the field it writes, as the <c>write</c> condition gives it; <see langword="null"/> for the render path.</summary>
    public string? Write { get; init; }

    /// <summary>The ID of the rule that classified it or stopped on it, or <see langword="null"/> for the engine's own verdict.</summary>
    public string? Rule { get; init; }

    /// <summary>The ID of the rule's outcome, or <see langword="null"/> when none applied.</summary>
    public string? Outcome { get; init; }

    /// <summary>The engine's verdict, when no outcome applied; <see langword="null"/> when one did, or a rule stopped.</summary>
    public EngineVerdict? Verdict { get; init; }

    /// <summary>What isn't known, or <see langword="null"/>. An unknown the outcome names is left to the catalog.</summary>
    public UnknownResult? Unknown { get; init; }

    /// <summary>
    /// The conditions the ruling records, in its order, each with its value or the reason it has none;
    /// <see langword="null"/> when it records none.
    /// </summary>
    public OrderedDictionary<string, string>? Conditions { get; init; }

    /// <summary>
    /// What a <see cref="LandingMatch"/> of the ruling is called: its rule and outcome, the engine's verdict, or the rule
    /// that stopped.
    /// </summary>
    internal string Name => this switch
    {
        { Rule: { } rule, Outcome: { } outcome } => $"{rule}/{outcome}",
        { Verdict: { } verdict } => verdict.OutcomeName(),
        _ => Rule!,
    };

    /// <summary>
    /// The rulings of a landing as a sweep stores them: the render path's, then each field's in address order, a lookup
    /// slot's followed by those of the objects whose lookups it changes.
    /// </summary>
    /// <param name="classification">The landing's classification.</param>
    /// <param name="profile">The platform the landing is on.</param>
    /// <returns>The rulings.</returns>
    public static IEnumerable<StoredRuling> Of(LandingClassification classification, PlatformProfile profile)
    {
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentNullException.ThrowIfNull(profile);

        PlaceText places = new(profile);
        return
        [
            Of(new StoredRuling(), classification.Render),
            .. classification.Fields.SelectMany(static field => field.Affected.Prepend(field))
                .Select(field => Of(new StoredRuling { Place = StoredPlace.Of(field, places), Written = field.Written, Write = field.Write }, field)),
        ];
    }

    /// <summary>
    /// Reads a ruling back.
    /// </summary>
    /// <param name="json">What <see cref="ToJson"/> gave.</param>
    /// <returns>The ruling.</returns>
    /// <exception cref="JsonException"><paramref name="json"/> isn't a ruling.</exception>
    public static StoredRuling FromJson(string json) => JsonSerializer.Deserialize<StoredRuling>(json, Options) ?? throw new JsonException("Expected a ruling.");

    /// <summary>
    /// Writes the ruling as one line of JSON, which is the same for equal rulings.
    /// </summary>
    /// <returns>The JSON.</returns>
    public string ToJson() => JsonSerializer.Serialize(this, Options);

    private static StoredRuling Of(StoredRuling stored, Ruling ruling) => stored with
    {
        Rule = ruling.Rule?.Id,
        Outcome = ruling.Outcome?.Id,
        Verdict = ruling.Verdict,
        Unknown = ruling.Outcome is null ? ruling.Unknown : null,
        Conditions = ruling.Conditions is [] ? null : RulingResult.ConditionsOf(ruling),
    };
}

/// <summary>
/// Which field a <see cref="StoredRuling"/> is for, as <see cref="FieldIdentity"/> and <see cref="BlockIdentity"/> name
/// it. Memory that holds no named object has only its block and size.
/// </summary>
public sealed record StoredPlace
{
    /// <summary>The region, as a rule file names it.</summary>
    public string? Region { get; init; }

    /// <summary>The object's most specific type.</summary>
    public string? Type { get; init; }

    /// <summary>The object's asset name, or <see langword="null"/> when it has none or none is known.</summary>
    [JsonPropertyName("object")]
    public string? ObjectName { get; init; }

    /// <summary>Which object, record or entry of its block it is, or <see langword="null"/> when the block holds one.</summary>
    public int? Element { get; init; }

    /// <summary>The object's asset ID, or <see langword="null"/> when it has none or none is known.</summary>
    public uint? Id { get; init; }

    /// <summary>The field, or its offset as <c>+0x24</c> where no layout names it.</summary>
    public string? Name { get; init; }

    /// <summary>The field's offset in its object, record or entry, or <see langword="null"/> outside one.</summary>
    [JsonConverter(typeof(OffsetConverter))]
    public uint? Offset { get; init; }

    /// <summary>The field's size in bytes.</summary>
    public int Size { get; init; }

    /// <summary>What kind of memory the field lies in.</summary>
    public BlockKind Block { get; init; }

    /// <summary>The return address of its block's allocation, or <see langword="null"/> when no block ever held it.</summary>
    public uint? Caller { get; init; }

    /// <summary>
    /// Where the field is, as <see cref="LandingView.Place"/> prints it, or <see langword="null"/> when that is the
    /// object, its type and <see cref="Name"/>.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// Where the field is, as <see cref="LandingView.Place"/> prints it.
    /// </summary>
    [JsonIgnore]
    public string Where => Text ?? $"{PlaceText.WithType(ObjectName, Type ?? "", Element, Id)} · {Name}";

    internal static StoredPlace Of(FieldClassification classification, PlaceText places)
    {
        FieldIdentity field = FieldIdentity.Of(classification);
        BlockIdentity block = BlockIdentity.Of(classification.Field);

        StoredPlace place = new()
        {
            Region = field.Region,
            Type = field.Type,
            ObjectName = field.ObjectName,
            Element = field.Element,
            Id = field.Id,
            Name = field.Name,
            Offset = field.Region is null ? null : field.Offset,
            Size = field.Size,
            Block = block.Kind,
            Caller = block.Caller,
        };
        string text = places.Where(classification);
        return place.Where == text ? place : place with { Text = text };
    }
}
