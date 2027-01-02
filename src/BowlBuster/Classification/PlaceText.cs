using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;

namespace BowlBuster.Classification;

/// <summary>
/// Prints which object, record or memory a field lies in.
/// </summary>
internal sealed class PlaceText(PlatformProfile profile)
{
    /// <summary>
    /// An object as a sentence names it: its asset's name, or its type and element.
    /// </summary>
    public static string Object(FieldIdentity field) => Object(field.ObjectName, field.Type!, field.Element);

    /// <summary>
    /// Where a field is: what it lies in, and its name in it.
    /// </summary>
    public string Where(FieldClassification field) => field.Target switch
    {
        LookupTarget { Entry: { IsPointer: var isPointer } entry } => $"{Of(entry)} · {(isPointer ? "pointer" : "id")}{Held(entry)}",
        RuleTarget { Owner.Region: "pointer-array" } or VerdictTarget => Of(field),
        UnknownRegionTarget => $"{Of(field)}, {Classifier.Offset(field.Field.Region.Offset)}",
        _ => $"{Of(field)} · {FieldIdentity.Of(field).Name}",
    };

    /// <summary>
    /// What a field lies in, with its object's most specific type.
    /// </summary>
    public string Of(FieldClassification classification) => FieldIdentity.Of(classification) is { Region: "live" or "asset" } field
        ? WithType(field.ObjectName, field.Type!, field.Element, field.Id)
        : Of(classification.Field);

    /// <summary>
    /// What a live block holds there, without the field.
    /// </summary>
    public string Of(RegionName name) => name switch
    {
        LiveObjectName live => WithType(live.Asset?.Name, live.Type.Name, live.Element, live.Id),
        LayerAssetName asset => WithType(asset.Asset.Name, asset.Asset.Class.Name, null, asset.Asset.Id),
        LayerPaddingName padding => $"padding between {padding.Before.Name} and {padding.After.Name}, {Layer(padding.Layer)}",
        LayerSlackName slack => $"padding after {slack.Last.Name}, {Layer(slack.Layer)}",
        AssetDirectoryName directory => $"{directory.Asset.Name}'s record in {Archive(directory.Archive)}'s asset directory",
        LookupEntryName lookup => $"lookup slot {lookup.Slot}",
        PointerEntryName { Owner: LiveObjectName owner } entry => $"entry {entry.Entry} of {Object(owner.Asset?.Name, owner.Type.Name, owner.Element)}'s {entry.Array}",
        PointerEntryName entry => $"entry {entry.Entry} of {entry.Array}",
        SceneName => "the scene",
        EnvName => "the scene's environment",
        WalkRecordName { Record: { } record } walk => $"walk record {record} of category {walk.Category}",
        WalkRecordName walk => $"the list of walk category {walk.Category}",
        ModelMatrixName matrix => $"{Instance(matrix.Pool, matrix.Instance)}, bone matrix {matrix.Matrix}",
        ModelPoolHeaderName header => $"{Pool(header.Pool)}'s header",
        ModelInstanceName model => Instance(model.Pool, model.Instance),
        ParticlePoolName particles => $"particle pool chunk {particles.Chunk}",
        RecordArrayName records => $"{records.Array} record {records.Record}",
        UnknownRegionName unknown => Allocated(unknown.Caller),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private string Of(LandingField field) => field switch
    {
        { Name: { } name } => Of(name),
        { Region: { Kind: RegionKind.Header, Block: { } block } } => $"the header of {Allocated(block.Request.Caller)}",
        { Region: { Kind: RegionKind.Block, Block: { } block } } => Allocated(block.Request.Caller),
        { Region.Kind: RegionKind.Padding } => "padding between two blocks",
        { Region.Kind: RegionKind.Freed } => "memory this load freed",
        _ => "above this load's heap",
    };

    private static string Object(string? name, string type, int? element) =>
        !string.IsNullOrEmpty(name) ? name : element is { } index ? $"{type} #{index}" : type;

    private static string? Held(LookupEntryName entry) => entry switch
    {
        { Asset.Name: { Length: > 0 } name } => $" ({name})",
        { Id: { } id } => $" (id 0x{id:X8})",
        _ => null,
    };

    public static string WithType(string? name, string type, int? element, uint? id) =>
        !string.IsNullOrEmpty(name) ? $"{name} ({type})" : id is { } known ? $"{Object(null, type, element)} (id 0x{known:X8})" : Object(null, type, element);

    private string Instance(ModelPoolShape? pool, int instance) => pool is { } shape ? $"{Pool(shape)}'s instance {instance}" : "a model instance";

    private string Pool(ModelPoolShape shape) => $"model pool {profile.Pools.Shapes.Index().First(pool => pool.Item == shape).Index}";

    public static string Layer(LayerId layer) => $"{Archive(layer.Archive)} layer {layer.Layer}";

    public static string Allocated(uint caller) => $"a block allocated from 0x{caller:X}";

    private static string Archive(string archive) => archive.Replace('\\', '/');
}
