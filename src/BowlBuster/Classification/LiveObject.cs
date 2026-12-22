using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification;

/// <summary>
/// The live object a field belongs to, read before the landing and as the landing leaves it.
/// </summary>
internal sealed class LiveObject(FieldContext context, LiveObjectName name)
    : WrittenRecord(context, context.Field.Address - name.OffsetInObject, name.Type.Fields)
{
    public LiveType Type => name.Type;

    /// <summary>
    /// Whether the game calls the object's update function every frame.
    /// </summary>
    public bool IsUpdated(PlatformProfile profile)
    {
        PlacedBlock block = Context.Field.Region.Block!.Value;
        if (SceneObjects.Of(Context.Landing.Memory, block.Position, profile)?.Updated is { } updated)
            return updated.Contains(block.Request.Address + (Address - block.Address));

        Missing ??= Unavailable.NoOriginalBytes;
        return false;
    }

    /// <summary>
    /// Reads a byte of what a pointer field points at, before the landing.
    /// </summary>
    public byte ByteAt(string pointer, uint offset)
    {
        uint value = Before(pointer);
        if (Missing is not null) return 0;

        if (Context.Landing.Memory.Follow(AddressOf(FieldNamed(pointer)), value) is { } followed) return (byte)Read(followed + offset, 1);

        Missing = Unavailable.NoOriginalBytes;
        return 0;
    }
}
