using BowlBuster.Platforms;
using BowlBuster.Recordings;
using System.Text;

namespace BowlBuster.Landings;

/// <summary>
/// An asset of an archive layer, as a name points at it.
/// </summary>
/// <param name="Id">The asset's ID.</param>
/// <param name="Name">The asset's name as the archive stores it.</param>
/// <param name="Class">The EvilHop class the asset is read as, such as <c>CounterAsset</c>.</param>
public readonly record struct AssetRef(uint Id, string Name, Type Class);

/// <summary>
/// What a live block holds at an offset, as far as the block's kind can say.
/// </summary>
public abstract record RegionName
{
    /// <summary>How far the name reaches.</summary>
    public abstract NamingDepth Depth { get; }

    /// <summary>
    /// What the named byte belongs to, as one name for all its bytes: this name with its offset moved to the start of the
    /// field, or, where no field is named, to the start of the element, so two bytes of one field, or two unnamed bytes
    /// of one element, have equal pieces.
    /// </summary>
    public abstract RegionName Piece { get; }

    /// <summary>
    /// The field the named byte lies in and its offset in it, or <see langword="null"/> where no field is named.
    /// </summary>
    public virtual FieldPosition? InField => null;

    /// <summary>
    /// Prints the members every name has, for <see cref="object.ToString"/>. <see cref="Piece"/> is left out, since it is
    /// a name with a piece of its own.
    /// </summary>
    /// <param name="builder">Where to print them.</param>
    /// <returns><see langword="true"/>, since there is always one to print.</returns>
    protected virtual bool PrintMembers(StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Append(nameof(Depth)).Append(" = ").Append(Depth);
        return true;
    }

    private protected static FieldPosition? Position(LiveField? field, uint offset) => field is null ? null : new(field, offset - field.Offset);
}

/// <summary>
/// Where a byte lies in a named field.
/// </summary>
/// <param name="Field">The field.</param>
/// <param name="Offset">The byte's offset from the field's first byte.</param>
public readonly record struct FieldPosition(LiveField Field, uint Offset);

/// <summary>
/// How far a <see cref="RegionName"/> reaches into its block, from the allocation's caller alone to the field.
/// </summary>
public enum NamingDepth
{
    /// <summary>Only the allocation's caller: an unknown region.</summary>
    Caller,

    /// <summary>What kind of block it is.</summary>
    Kind,

    /// <summary>Which element of the block, by index.</summary>
    Element,

    /// <summary>Which object or asset the element is.</summary>
    Identity,

    /// <summary>Which field of the object, or bytes that have no fields, such as the padding between two assets.</summary>
    Field,
}

/// <summary>
/// Inside an asset of a class-1 archive layer.
/// </summary>
/// <param name="Layer">The archive and layer.</param>
/// <param name="Asset">The asset.</param>
/// <param name="OffsetInAsset">The offset from the asset's first byte.</param>
/// <param name="Field">
/// The asset's field that covers the offset, named by its member path in EvilHop's field map (<c>Physical.BaseId</c>,
/// <c>Links[2].Params[1]</c>, <c>InitialValue.Padding</c>), or <see langword="null"/> when EvilHop doesn't name the
/// bytes there: a read it hasn't named, or bytes it doesn't parse.
/// </param>
public sealed record LayerAssetName(LayerId Layer, AssetRef Asset, uint OffsetInAsset, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInAsset = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, OffsetInAsset);

    /// <inheritdoc/>
    public override NamingDepth Depth => Field is not null ? NamingDepth.Field : NamingDepth.Identity;
}

/// <summary>
/// In the padding between two assets of a class-1 archive layer.
/// </summary>
/// <param name="Layer">The archive and layer.</param>
/// <param name="Before">The asset that ends where the padding starts.</param>
/// <param name="After">The asset that starts where the padding ends.</param>
/// <param name="OffsetInPadding">The offset from the padding's first byte.</param>
public sealed record LayerPaddingName(LayerId Layer, AssetRef Before, AssetRef After, uint OffsetInPadding) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInPadding = 0 };

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Field;
}

/// <summary>
/// In a class-1 layer's block past its last asset, where the block's size is rounded up from the layer's image.
/// </summary>
/// <param name="Layer">The archive and layer.</param>
/// <param name="Last">The layer's last asset.</param>
/// <param name="OffsetPastEnd">The offset from the image's end.</param>
public sealed record LayerSlackName(LayerId Layer, AssetRef Last, uint OffsetPastEnd) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetPastEnd = 0 };

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Field;
}

/// <summary>
/// Inside an object of a live object array.
/// </summary>
/// <param name="Type">The array's type.</param>
/// <param name="Element">The object's index in the array.</param>
/// <param name="Id">The object's ID from the load's capture, or <see langword="null"/> when there's no capture or it holds 0.</param>
/// <param name="Asset">The asset of that ID in the load's archives, or <see langword="null"/> when the disc doesn't name it.</param>
/// <param name="OffsetInObject">The offset from the object's first byte.</param>
/// <param name="Field">The field that covers the offset, or <see langword="null"/> when the layout names none there.</param>
public sealed record LiveObjectName(LiveType Type, int Element, uint? Id, AssetRef? Asset, uint OffsetInObject, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInObject = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, OffsetInObject);

    /// <inheritdoc/>
    public override NamingDepth Depth => Field is not null ? NamingDepth.Field
        : Id is not null ? NamingDepth.Identity
        : NamingDepth.Element;
}

/// <summary>
/// In a record of an archive's asset directory.
/// </summary>
/// <param name="Archive">The archive, named as a recording names it.</param>
/// <param name="Record">The record's index.</param>
/// <param name="Asset">The record's asset.</param>
/// <param name="OffsetInRecord">The offset from the record's first byte.</param>
/// <param name="Field">The field that covers the offset, or <see langword="null"/> when the layout names none there.</param>
public sealed record AssetDirectoryName(string Archive, int Record, AssetRef Asset, uint OffsetInRecord, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInRecord = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, OffsetInRecord);

    /// <inheritdoc/>
    public override NamingDepth Depth => Field is not null ? NamingDepth.Field : NamingDepth.Identity;
}

/// <summary>
/// In a slot of the object lookup table, which holds an ID and a pointer to its live base.
/// </summary>
/// <param name="Slot">The slot's index.</param>
/// <param name="IsPointer">Whether the offset is in the slot's pointer rather than its ID.</param>
/// <param name="Id">The slot's ID from the load's capture, or <see langword="null"/> when there's no capture or the slot is empty.</param>
/// <param name="Asset">The asset of that ID in the load's archives, or <see langword="null"/> when the disc doesn't name it.</param>
public sealed record LookupEntryName(int Slot, bool IsPointer, uint? Id, AssetRef? Asset) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this;

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Field;
}

/// <summary>
/// In an entry of an array of pointers: the base array, the scene's entity arrays, a group's items, or a pointer list.
/// </summary>
/// <param name="Array">The array's name, as the field that holds it is named.</param>
/// <param name="Entry">The entry's index.</param>
/// <param name="Target">What the entry points at in the load's capture, or <see langword="null"/> when there's no capture or it points at no live block.</param>
/// <param name="Owner">The field that holds the array, for an array whose owner is looked up, or <see langword="null"/>.</param>
public sealed record PointerEntryName(string Array, int Entry, RegionName? Target, RegionName? Owner = null) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this;

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Field;
}

/// <summary>
/// In the scene's <c>zScene</c> record.
/// </summary>
/// <param name="OffsetInScene">The offset from the record's first byte.</param>
/// <param name="Field">The field that covers the offset, or <see langword="null"/> when the layout names none there.</param>
public sealed record SceneName(uint OffsetInScene, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInScene = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, OffsetInScene);

    /// <inheritdoc/>
    public override NamingDepth Depth => Field is not null ? NamingDepth.Field : NamingDepth.Kind;
}

/// <summary>
/// In the scene's <c>xEnv</c>, whose fields aren't known.
/// </summary>
/// <param name="OffsetInEnv">The offset from its first byte.</param>
public sealed record EnvName(uint OffsetInEnv) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInEnv = 0 };

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Kind;
}

/// <summary>
/// In a walk record, or in the list of words that follows a category's records.
/// </summary>
/// <param name="Category">The walk category.</param>
/// <param name="Record">The record's index in its category, or <see langword="null"/> in the category's list.</param>
/// <param name="Offset">The offset from the record's first byte, or from the list's.</param>
/// <param name="Field">The record's field that covers the offset, or <see langword="null"/> in the list or where the layout names none.</param>
public sealed record WalkRecordName(int Category, int? Record, uint Offset, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { Offset = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, Offset);

    /// <inheritdoc/>
    public override NamingDepth Depth => Field is not null || Record is null ? NamingDepth.Field : NamingDepth.Element;
}

/// <summary>
/// In a bone matrix of a model pool or a standalone model instance.
/// </summary>
/// <param name="Pool">The pool, or <see langword="null"/> for a standalone instance.</param>
/// <param name="Instance">The index of the instance the matrix belongs to; 0 for a standalone instance.</param>
/// <param name="Matrix">The matrix's index among the instance's.</param>
/// <param name="OffsetInMatrix">The offset from the matrix's first byte.</param>
public sealed record ModelMatrixName(ModelPoolShape? Pool, int Instance, int Matrix, uint OffsetInMatrix) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInMatrix = 0 };

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Field;
}

/// <summary>
/// In a model pool's header.
/// </summary>
/// <param name="Pool">The pool.</param>
/// <param name="OffsetInHeader">The offset from the header's first byte.</param>
/// <param name="Field">The field that covers the offset.</param>
public sealed record ModelPoolHeaderName(ModelPoolShape Pool, uint OffsetInHeader, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInHeader = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, OffsetInHeader);

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Field;
}

/// <summary>
/// In a model instance of a pool, or a standalone one.
/// </summary>
/// <param name="Pool">The pool, or <see langword="null"/> for a standalone instance.</param>
/// <param name="Instance">The instance's index in the pool; 0 for a standalone instance.</param>
/// <param name="OffsetInInstance">The offset from the instance's first byte.</param>
/// <param name="Field">The field that covers the offset, or <see langword="null"/> when the layout names none there.</param>
public sealed record ModelInstanceName(ModelPoolShape? Pool, int Instance, uint OffsetInInstance, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInInstance = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, OffsetInInstance);

    /// <inheritdoc/>
    public override NamingDepth Depth => Field is not null ? NamingDepth.Field : NamingDepth.Element;
}

/// <summary>
/// In a chunk of the particle pool, whose elements are in the format of whichever particle client holds the chunk.
/// </summary>
/// <param name="Chunk">The chunk's index.</param>
/// <param name="OffsetInChunk">The offset from the chunk's first byte.</param>
public sealed record ParticlePoolName(int Chunk, uint OffsetInChunk) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInChunk = 0 };

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Element;
}

/// <summary>
/// In a record of an array of fixed-size records.
/// </summary>
/// <param name="Array">The array's name.</param>
/// <param name="Record">The record's index.</param>
/// <param name="OffsetInRecord">The offset from the record's first byte.</param>
/// <param name="Field">The field that covers the offset, or <see langword="null"/> when the layout names none there.</param>
public sealed record RecordArrayName(string Array, int Record, uint OffsetInRecord, LiveField? Field) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this with { OffsetInRecord = Field?.Offset ?? 0 };

    /// <inheritdoc/>
    public override FieldPosition? InField => Position(Field, OffsetInRecord);

    /// <inheritdoc/>
    public override NamingDepth Depth => Field is not null ? NamingDepth.Field : NamingDepth.Element;
}

/// <summary>
/// In a block no layout names yet, known only by the return address of its allocation: an unknown region.
/// </summary>
/// <param name="Caller">The allocation's caller.</param>
public sealed record UnknownRegionName(uint Caller) : RegionName
{
    /// <inheritdoc/>
    public override RegionName Piece => this;

    /// <inheritdoc/>
    public override NamingDepth Depth => NamingDepth.Caller;
}
