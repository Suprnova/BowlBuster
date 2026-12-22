using EvilHop.Assets;

namespace BowlBuster.Platforms;

/// <summary>
/// How a field's bytes are read: EvilHop's <see cref="FieldKind"/>s, and the kinds only live structures have.
/// </summary>
/// <remarks>
/// A field larger than one value of its kind holds an array of them: an <see cref="Address"/> field of 8 bytes is two
/// addresses.
/// </remarks>
public enum ValueKind
{
    /// <summary>Bytes whose type nothing has established.</summary>
    Bytes,

    /// <summary>An unsigned byte.</summary>
    U8,

    /// <summary>A signed byte.</summary>
    S8,

    /// <summary>A signed 16-bit integer.</summary>
    S16,

    /// <summary>An unsigned 16-bit integer.</summary>
    U16,

    /// <summary>A signed 32-bit integer.</summary>
    S32,

    /// <summary>An unsigned 32-bit integer.</summary>
    U32,

    /// <summary>A 32-bit float.</summary>
    F32,

    /// <summary>Two consecutive <see cref="F32"/>s.</summary>
    Vector2,

    /// <summary>Three consecutive <see cref="F32"/>s.</summary>
    Vector3,

    /// <summary>Three consecutive <see cref="F32"/>s, a colour.</summary>
    Rgb,

    /// <summary>Three consecutive bytes, a colour's channels from 0 to 255.</summary>
    Rgb24,

    /// <summary>Four consecutive <see cref="F32"/>s, a colour with alpha.</summary>
    Rgba,

    /// <summary>Four consecutive bytes, a colour's channels and alpha from 0 to 255.</summary>
    Rgba32,

    /// <summary>An asset's ID.</summary>
    AssetId,

    /// <summary>A pointer: an address the game loads and follows, to data or to code it calls.</summary>
    Address,

    /// <summary>Bits the game tests one by one, named by <see cref="LiveField.Values"/> where an enum names them.</summary>
    Flags,

    /// <summary>A number <see cref="LiveField.Values"/> names.</summary>
    Enum,

    /// <summary>A base type: the ID of the live type the game builds an object as.</summary>
    BaseType,
}

/// <summary>
/// Facts about <see cref="ValueKind"/>s.
/// </summary>
public static class ValueKinds
{
    /// <summary>
    /// The size of one value of a kind. A <see cref="ValueKind.Flags"/> or <see cref="ValueKind.Enum"/> value is the
    /// whole field, so its size is the field's.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="fieldSize">The size of the field that holds it.</param>
    /// <returns>The size in bytes.</returns>
    public static uint ValueSize(this ValueKind kind, uint fieldSize) => kind switch
    {
        ValueKind.Bytes or ValueKind.U8 or ValueKind.S8 or ValueKind.BaseType => 1,
        ValueKind.S16 or ValueKind.U16 => 2,
        ValueKind.S32 or ValueKind.U32 or ValueKind.F32 or ValueKind.AssetId or ValueKind.Address or ValueKind.Rgba32 => 4,
        ValueKind.Vector2 => 8,
        ValueKind.Vector3 or ValueKind.Rgb => 12,
        ValueKind.Rgb24 => 3,
        ValueKind.Rgba => 16,
        ValueKind.Flags or ValueKind.Enum => fieldSize,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// The kind of an asset's field: a base type, flags or an enum where EvilHop says what the number means, or else the
    /// kind EvilHop reads its bytes as.
    /// </summary>
    /// <param name="field">EvilHop's field.</param>
    /// <returns>The kind.</returns>
    public static ValueKind From(FieldEntry field) => field switch
    {
        { IsBaseType: true } => ValueKind.BaseType,
        { EnumType: { } values } => values.IsDefined(typeof(FlagsAttribute), inherit: false) ? ValueKind.Flags : ValueKind.Enum,
        _ => From(field.Kind),
    };

    /// <summary>
    /// The kind EvilHop reads a field's bytes as.
    /// </summary>
    /// <param name="kind">EvilHop's kind.</param>
    /// <returns>The same kind.</returns>
    public static ValueKind From(FieldKind kind) => Enum.Parse<ValueKind>(kind.ToString());
}
