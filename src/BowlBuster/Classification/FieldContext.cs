using BowlBuster.Catalog;
using BowlBuster.Landings;

namespace BowlBuster.Classification;

/// <summary>
/// What a condition is evaluated against: a landing and where it is. The render path's conditions see only this; a
/// field's see a <see cref="FieldContext"/>.
/// </summary>
/// <param name="Landing">The landing.</param>
/// <param name="Platform">The platform the landing is on, as the catalog writes it.</param>
/// <param name="Scene">The scene of the load the landing is in, as its tag.</param>
public record ConditionContext(Landing Landing, string Platform, string Scene);

/// <summary>
/// What a field's condition is evaluated against: a field a landing touches, where the landing is, and the field's
/// bytes before and after it.
/// </summary>
/// <param name="Landing">The landing.</param>
/// <param name="Field">The field.</param>
/// <param name="Target">What the field is to the classifier.</param>
/// <param name="Platform">The platform the landing is on, as the catalog writes it.</param>
/// <param name="Scene">The scene of the load the landing is in, as its tag.</param>
public sealed record FieldContext(Landing Landing, LandingField Field, FieldTarget Target, string Platform, string Scene)
    : ConditionContext(Landing, Platform, Scene)
{
    /// <summary>
    /// Which value the landing writes to the field: <see cref="CatalogNames.WrittenZero"/>,
    /// <see cref="CatalogNames.WrittenFloat"/> or <see cref="CatalogNames.WrittenBoth"/>.
    /// </summary>
    public string Written
    {
        get
        {
            bool zero = Field.Writes.Any(static write => write.Word.Written is 0);
            bool nonzero = Field.Writes.Any(static write => write.Word.Written is not 0);

            return zero && nonzero ? CatalogNames.WrittenBoth : zero ? CatalogNames.WrittenZero : CatalogNames.WrittenFloat;
        }
    }

    /// <summary>
    /// How much of the field the landing writes: <see cref="CatalogNames.WriteWhole"/> or
    /// <see cref="CatalogNames.WritePartial"/>.
    /// </summary>
    public string Write => Field.IsWhole ? CatalogNames.WriteWhole : CatalogNames.WritePartial;

    /// <summary>
    /// The field's bytes before the landing, from its load's capture or the disc.
    /// </summary>
    public FieldBytes Original => field ??= FieldBytes.Read(Landing.Memory, Field.Address, Field.Size);

    /// <summary>
    /// The field's bytes after the landing: the written bytes, and the original bytes where nothing was written. A whole
    /// write's are always known; a partial one's need the original bytes.
    /// </summary>
    public FieldBytes Value => field ??= Apply();

    private FieldBytes Apply()
    {
        if (!Field.IsWhole && Original.Bytes is null) return Original;

        byte[] bytes = Field.IsWhole ? new byte[Field.Size] : [.. Original.Bytes!];
        foreach (FieldWrite write in Field.Writes)
            for (int index = 0; index < write.Bytes.Count; index++) bytes[write.FieldOffset + index] = write.Bytes[index];

        return new FieldBytes(bytes, null);
    }
}

/// <summary>
/// A field's bytes, or the reason they can't be known.
/// </summary>
/// <param name="Bytes">The bytes, in memory order, or <see langword="null"/> when they can't be known.</param>
/// <param name="Reason">Why they can't be known, or <see langword="null"/> when they are.</param>
public sealed record FieldBytes(IReadOnlyList<byte>? Bytes, Unavailable? Reason)
{
    /// <summary>
    /// Where original bytes came from, or <see langword="null"/> when they can't be known or are the bytes after a
    /// landing.
    /// </summary>
    public ByteSource? Source { get; init; }

    /// <summary>
    /// Bytes that can't be known.
    /// </summary>
    /// <param name="reason">Why.</param>
    /// <returns>The bytes.</returns>
    public static FieldBytes Missing(Unavailable reason) => new(null, reason);

    internal static FieldBytes Read(LandingMemory memory, uint address, uint size)
    {
        for (uint at = 0; at < size; at++)
            if (memory.IsVolatile(address + at)) return Missing(Unavailable.VolatileOriginal);

        byte[] bytes = new byte[size];
        return memory.Read(address, bytes) is { } source ? new FieldBytes(bytes, null) { Source = source } : Missing(Unavailable.NoOriginalBytes);
    }
}
