using BowlBuster.Catalog;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BowlBuster.Classification;

/// <summary>
/// A <see cref="LandingClassification"/> as results store it: IDs, names and values, with no rule text. Serialize it
/// with <see cref="JsonOptions"/>.
/// </summary>
/// <param name="Render">What the render path does.</param>
/// <param name="Fields">What the landing does to each touched field, in address order.</param>
public sealed record LandingResult(RenderResult Render, IReadOnlyList<FieldResult> Fields)
{
    /// <summary>
    /// How a result is written as JSON and read back: camel-case names, addresses and IDs as <c>0x</c> strings, and
    /// every value present, <see langword="null"/> where there is none.
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = ResultJson.CreateOptions();

    /// <summary>
    /// The result of a classification.
    /// </summary>
    /// <param name="classification">The classification.</param>
    /// <returns>The result.</returns>
    public static LandingResult Of(LandingClassification classification)
    {
        ArgumentNullException.ThrowIfNull(classification);
        return new(RulingResult.Of(new RenderResult(), classification.Render), [.. classification.Fields.Select(FieldResult.Of)]);
    }
}

/// <summary>
/// What a landing does to a field or to the render path, as results store it.
/// </summary>
public abstract record RulingResult
{
    /// <summary>The ID of the rule that classified it or stopped on it, or <see langword="null"/> for the engine's own verdict.</summary>
    public string? Rule { get; init; }

    /// <summary>
    /// The ID of the rule's outcome, or the engine's verdict as <see cref="EngineVerdicts.OutcomeName"/> names it;
    /// <see langword="null"/> when the rule stopped on a condition it couldn't evaluate.
    /// </summary>
    public string? Outcome { get; init; }

    /// <summary>What the landing does.</summary>
    public IReadOnlyList<Effect> Effects { get; init; } = [];

    /// <summary>A crash a harness run shows, or <see langword="null"/>.</summary>
    public CrashWindow? Crash { get; init; }

    /// <summary>What isn't known, or <see langword="null"/>.</summary>
    public UnknownResult? Unknown { get; init; }

    /// <summary>What backs the outcome's claim, or <see langword="null"/> when it claims nothing.</summary>
    public OutcomeStatus? Status { get; init; }

    /// <summary>Whether the outcome's evidence traces every step.</summary>
    public bool Traced { get; init; }

    /// <summary>
    /// The conditions the ruling records, in its order, each with its value as the catalog writes it or the reason it
    /// has none.
    /// </summary>
    [JsonPropertyOrder(2)]
    public OrderedDictionary<string, string> Conditions { get; init; } = [];

    /// <summary>The IDs of the hypotheses it definitely matches.</summary>
    [JsonPropertyOrder(2)]
    public IReadOnlyList<string> Hypotheses { get; init; } = [];

    internal static T Of<T>(T result, Ruling ruling)
        where T : RulingResult => (T)((RulingResult)result with
        {
            Rule = ruling.Rule?.Id,
            Outcome = ruling.Outcome?.Id ?? ruling.Verdict?.OutcomeName(),
            Effects = ruling.Effects,
            Crash = ruling.Crash,
            Unknown = ruling.Unknown,
            Status = ruling.Status,
            Traced = ruling.Traced,
            Conditions = ConditionsOf(ruling),
            Hypotheses = [.. ruling.Hypotheses.Select(static hypothesis => hypothesis.Id)],
        });

    internal static OrderedDictionary<string, string> ConditionsOf(Ruling ruling) =>
        new(ruling.Conditions.Select(static condition => KeyValuePair.Create(condition.Key, condition.Value.Value ?? condition.Value.Reason!.Value.ReasonName())));
}

/// <summary>
/// What the render path does with the stale instance, as results store it.
/// </summary>
public sealed record RenderResult : RulingResult;

/// <summary>
/// What a landing does to one field, as results store it.
/// </summary>
/// <param name="Field">The field.</param>
/// <param name="Block">The memory it lies in.</param>
/// <param name="Written">Which value the landing writes, as the <c>written</c> condition gives it.</param>
/// <param name="Write">How much of the field it writes, as the <c>write</c> condition gives it.</param>
public sealed record FieldResult(FieldIdentity Field, BlockIdentity Block, string Written, string Write) : RulingResult
{
    /// <summary>The field's bytes before and after the landing.</summary>
    [JsonPropertyOrder(1)]
    public required FieldValues Values { get; init; }

    /// <summary>For a lookup slot, a result for each object whose lookups the write changes; otherwise empty.</summary>
    [JsonPropertyOrder(3)]
    public IReadOnlyList<FieldResult> Affected { get; init; } = [];

    internal static FieldResult Of(FieldClassification classification) => Of(
        new FieldResult(FieldIdentity.Of(classification), BlockIdentity.Of(classification.Field), classification.Written, classification.Write)
        {
            Values = FieldValues.Of(classification),
            Affected = [.. classification.Affected.Select(Of)],
        },
        classification);
}

/// <summary>
/// Which field a result is for. Memory that holds no named object has no region, type, chain or name.
/// </summary>
/// <param name="Region">The region, as a rule file names it.</param>
/// <param name="Type">The most specific type of <paramref name="Chain"/>.</param>
/// <param name="Chain">The object's type chain, most general first.</param>
/// <param name="ObjectName">The object's asset name, or <see langword="null"/> when it has none or none is known.</param>
/// <param name="Element">Which object, record or entry of its block it is, or <see langword="null"/> when the block holds one.</param>
/// <param name="Id">The object's asset ID, or <see langword="null"/> when it has none or none is known.</param>
/// <param name="Name">
/// The layout's field, an asset field's EvilHop path with its real indices, a lookup field of an affected object, or
/// the offset in the object, as <c>+0x24</c>, where no layout names the bytes.
/// </param>
/// <param name="Offset">
/// The field's offset in its object, record or entry. In memory that holds no named object, the offset
/// <see cref="LandingRegion.Offset"/> gives; for an affected object, <see langword="null"/>.
/// </param>
/// <param name="Address">The field's simulated address: for an affected object, its lookup slot's.</param>
/// <param name="Size">The field's size in bytes.</param>
/// <param name="Kind">How the game reads the field's bytes.</param>
public sealed record FieldIdentity(
    string? Region,
    string? Type,
    IReadOnlyList<string> Chain,
    [property: JsonPropertyName("object")] string? ObjectName,
    int? Element,
    uint? Id,
    string? Name,
    [property: JsonConverter(typeof(OffsetConverter))] uint? Offset,
    uint Address,
    int Size,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ValueKind>))] ValueKind Kind)
{
    private const string Lookup = "lookup";

    internal static FieldIdentity Of(FieldClassification classification)
    {
        LandingField field = classification.Field;
        (FieldOwner? owner, string? name, uint? offset) = classification.Target switch
        {
            RuleTarget target => Named(field, target.Owner, target.Field),
            UnreadDiscriminatorTarget target => Named(field, target.Owner, target.Field),
            UnnamedFieldTarget target => (target.Owner, Classifier.Offset(target.Offset), target.Offset),
            LookupTarget { Entry: var entry } => (new FieldOwner(Lookup, [Lookup], entry.Asset?.Name, entry.Slot, entry.Id), CatalogNames.Entry, entry.IsPointer ? 4u : 0),
            _ => ((FieldOwner?)null, (string?)null, (uint?)field.Region.Offset),
        };

        return new(owner?.Region, owner?.Type, owner?.Chain ?? [], owner?.ObjectName, owner?.Element, owner?.Id, name, offset, field.Address, (int)field.Size, field.Kind);
    }

    private static (FieldOwner? Owner, string? Name, uint? Offset) Named(LandingField field, FieldOwner owner, string claimed) => field.Name switch
    {
        { InField.Field: var named } => (owner, named.Name, named.Offset),
        PointerEntryName => (owner, claimed, 0),
        _ => (owner, claimed, null),
    };
}

/// <summary>
/// The memory a field lies in.
/// </summary>
/// <param name="Kind">What it is.</param>
/// <param name="Caller">The return address of its block's allocation, or <see langword="null"/> when no block ever held it.</param>
/// <param name="Position">The position in the chain of the load that placed the block, or <see langword="null"/>.</param>
/// <param name="Op">The allocation's position in that load, or <see langword="null"/>.</param>
/// <remarks>
/// Outside every live block, the block is the one <see cref="LandingRegion.Block"/> gives for that kind of memory.
/// </remarks>
public sealed record BlockIdentity(BlockKind Kind, uint? Caller, int? Position, int? Op)
{
    internal static BlockIdentity Of(LandingField field) => new(
        KindOf(field), field.Region.Block?.Request.Caller, field.Region.Block?.Position, field.Region.Block?.Op);

    private static BlockKind KindOf(LandingField field) => field.Region.Kind switch
    {
        RegionKind.Header => BlockKind.Header,
        RegionKind.Padding => BlockKind.Padding,
        RegionKind.Freed => BlockKind.Freed,
        RegionKind.AboveHeap => BlockKind.AboveHeap,
        _ => field.Name switch
        {
            LayerAssetName or LayerPaddingName or LayerSlackName => BlockKind.Layer,
            LiveObjectName => BlockKind.LiveObject,
            AssetDirectoryName => BlockKind.AssetDirectory,
            LookupEntryName => BlockKind.LookupTable,
            PointerEntryName => BlockKind.PointerArray,
            SceneName => BlockKind.Scene,
            EnvName => BlockKind.Env,
            WalkRecordName => BlockKind.WalkRecords,
            ModelMatrixName { Pool: null } or ModelInstanceName { Pool: null } => BlockKind.ModelInstance,
            ModelMatrixName or ModelPoolHeaderName or ModelInstanceName => BlockKind.ModelPool,
            ParticlePoolName => BlockKind.ParticlePool,
            RecordArrayName => BlockKind.RecordArray,
            _ => BlockKind.Unknown,
        },
    };
}

/// <summary>
/// The kinds of memory a field can lie in: what a live block holds, or memory outside every live block.
/// </summary>
public enum BlockKind
{
    /// <summary>A block no layout names, known only by its allocation's caller.</summary>
    Unknown,

    /// <summary>A class-1 archive layer.</summary>
    Layer,

    /// <summary>An array of live objects.</summary>
    LiveObject,

    /// <summary>An archive's asset directory.</summary>
    AssetDirectory,

    /// <summary>The object lookup table.</summary>
    LookupTable,

    /// <summary>An array of pointers.</summary>
    PointerArray,

    /// <summary>The scene's <c>zScene</c> record.</summary>
    Scene,

    /// <summary>The scene's <c>xEnv</c>.</summary>
    Env,

    /// <summary>The walk records.</summary>
    WalkRecords,

    /// <summary>A model pool.</summary>
    ModelPool,

    /// <summary>A model instance outside every pool.</summary>
    ModelInstance,

    /// <summary>The particle pool.</summary>
    ParticlePool,

    /// <summary>An array of fixed-size records.</summary>
    RecordArray,

    /// <summary>A block's header record: <see cref="RegionKind.Header"/>.</summary>
    Header,

    /// <summary>Alignment padding between two blocks: <see cref="RegionKind.Padding"/>.</summary>
    Padding,

    /// <summary>Memory the load popped and nothing reused: <see cref="RegionKind.Freed"/>.</summary>
    Freed,

    /// <summary>Memory above every allocation of the load: <see cref="RegionKind.AboveHeap"/>.</summary>
    AboveHeap,
}

/// <summary>
/// A field's bytes before and after a landing, each as little-endian <c>0x</c> words separated by spaces, or the
/// reason they can't be known.
/// </summary>
/// <param name="Value">The bytes after the landing.</param>
/// <param name="Original">The bytes before it.</param>
/// <param name="Source">Where the original bytes came from, or <see langword="null"/> when they can't be known.</param>
public sealed record FieldValues(string Value, string Original, ByteSource? Source)
{
    internal static FieldValues Of(FieldClassification classification) =>
        new(Text(classification.Value), Text(classification.Original), classification.Original.Source);

    private static string Text(FieldBytes bytes) => bytes.Bytes is { } known
        ? ValueText.Words([.. known.Select(static value => (byte?)value)])
        : bytes.Reason!.Value.ReasonName();
}
