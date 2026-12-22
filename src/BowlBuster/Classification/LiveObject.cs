using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Buffers.Binary;

namespace BowlBuster.Classification;

/// <summary>
/// The live object a field belongs to, read before the landing and as the landing leaves it.
/// </summary>
/// <remarks>
/// One landing can write several fields of an object, so code that runs after it sees all of them changed at once.
/// </remarks>
internal sealed class LiveObject(FieldContext context)
{
    private readonly LiveObjectName name = context.Field.Name as LiveObjectName ?? throw new ArgumentException("The field isn't a live object's.", nameof(context));

    public LiveType Type => name.Type;

    /// <summary>
    /// Why a value read so far can't be known, or <see langword="null"/> when all are. A value that can't be known reads
    /// as 0.
    /// </summary>
    public Unavailable? Missing { get; private set; }

    /// <summary>
    /// Reads a field's value before the landing.
    /// </summary>
    public uint Before(string field)
    {
        LiveField named = FieldNamed(field);
        return Read(AddressOf(named), named.Size);
    }

    /// <summary>
    /// Reads a field's value as the landing leaves it. A field the landing writes whole needs no original bytes.
    /// </summary>
    public uint After(string field)
    {
        LiveField named = FieldNamed(field);
        byte?[] written = Written(named);
        uint value = written.Contains(null) ? Read(AddressOf(named), named.Size) : 0;

        foreach ((int index, byte? landed) in written.Index())
            if (landed is { } it) value = (value & ~(0xFFu << (8 * index))) | ((uint)it << (8 * index));

        return value;
    }

    /// <summary>
    /// Reads a floating-point field's value as the landing leaves it.
    /// </summary>
    public float SingleAfter(string field) => BitConverter.UInt32BitsToSingle(After(field));

    /// <summary>
    /// Whether the landing writes any of a field.
    /// </summary>
    public bool Writes(string field) => Written(FieldNamed(field)).Any(static landed => landed is not null);

    /// <summary>
    /// Whether the game calls the object's update function every frame.
    /// </summary>
    public bool IsUpdated(PlatformProfile profile)
    {
        PlacedBlock block = context.Field.Region.Block!.Value;
        if (SceneObjects.Of(context.Landing.Memory, block.Position, profile)?.Updated is { } updated)
            return updated.Contains(block.Request.Address + (context.Field.Address - name.OffsetInObject - block.Address));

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

        if (context.Landing.Memory.Follow(AddressOf(FieldNamed(pointer)), value) is { } followed) return (byte)Read(followed + offset, 1);

        Missing = Unavailable.NoOriginalBytes;
        return 0;
    }

    private uint AddressOf(LiveField field) => context.Field.Address - name.OffsetInObject + field.Offset;

    private byte?[] Written(LiveField field) => [.. Enumerable.Range(0, (int)field.Size).Select(index => context.Landing.WrittenAt(AddressOf(field) + (uint)index))];

    private uint Read(uint address, uint size)
    {
        FieldBytes read = FieldBytes.Read(context.Landing.Memory, address, size);
        Missing ??= read.Reason;
        return read.Bytes is { } bytes ? BinaryPrimitives.ReadUInt32LittleEndian([.. bytes, .. new byte[sizeof(uint) - bytes.Count]]) : 0;
    }

    private LiveField FieldNamed(string field) => Type.Fields.Single(candidate => candidate.Name == field);
}
