using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Buffers.Binary;

namespace BowlBuster.Classification;

/// <summary>
/// A record a landing writes to, read by its layout's fields before the landing and as the landing leaves it.
/// </summary>
/// <remarks>
/// One landing can write several fields of a record, so code that runs after it sees all of them changed at once.
/// </remarks>
internal class WrittenRecord(FieldContext context, uint address, IReadOnlyList<LiveField> fields)
{
    protected FieldContext Context => context;

    protected uint Address => address;

    /// <summary>
    /// Why a value read so far can't be known, or <see langword="null"/> when all are. A value that can't be known reads
    /// as 0.
    /// </summary>
    public Unavailable? Missing { get; protected set; }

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

    protected uint AddressOf(LiveField field) => address + field.Offset;

    private byte?[] Written(LiveField field) => [.. Enumerable.Range(0, (int)field.Size).Select(index => context.Landing.WrittenAt(AddressOf(field) + (uint)index))];

    protected uint Read(uint address, uint size)
    {
        FieldBytes read = FieldBytes.Read(context.Landing.Memory, address, size);
        Missing ??= read.Reason;
        return read.Bytes is { } bytes ? BinaryPrimitives.ReadUInt32LittleEndian([.. bytes, .. new byte[sizeof(uint) - bytes.Count]]) : 0;
    }

    protected LiveField FieldNamed(string field) => fields.Single(candidate => candidate.Name == field);
}
