using BowlBuster.Platforms;
using System.Buffers.Binary;

namespace BowlBuster.Landings;

/// <summary>
/// Where a load's stale write falls and what lies under it, resolved against the heap as it stood at the load's cutoff.
/// </summary>
/// <param name="Sphere">The stale pointer the load writes through.</param>
/// <param name="PlayerEntity">The address of the player entity this load leaked, which names the player's lookup entry.</param>
/// <param name="Heap">The heap at the cutoff.</param>
/// <param name="Words">Every field the write stores and the render path reads, in the footprint's order.</param>
/// <param name="Fields">Every field the write puts bytes on, in address order.</param>
/// <param name="Memory">The original bytes and names of the load's live memory, beyond the footprint.</param>
public sealed record Landing(
    SphereAssignment Sphere, uint? PlayerEntity, LandingHeap Heap, IReadOnlyList<LandingWord> Words, IReadOnlyList<LandingField> Fields, LandingMemory Memory)
{
    /// <summary>
    /// Finds the word at an offset from the stale pointer.
    /// </summary>
    /// <param name="offset">The offset.</param>
    /// <returns>The word, or <see langword="null"/> when the footprint has none there.</returns>
    public LandingWord? WordAt(uint offset) => Words
        .Where(word => word.Word.Offset == offset)
        .Select(static word => (LandingWord?)word)
        .FirstOrDefault();

    /// <summary>
    /// Finds the byte the landing writes at an address.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The byte, or <see langword="null"/> when the landing doesn't write there.</returns>
    public byte? WrittenAt(uint address) => Words
        .Where(word => word.Word.Written is not null && address >= word.Address && address - word.Address < word.Word.Size)
        .Select(word => (byte?)(word.Word.Written >> (int)(8 * (address - word.Address))))
        .FirstOrDefault();
}

/// <summary>
/// The value of the stale sphere pointer.
/// </summary>
/// <param name="Position">The position in the chain of the load that set it.</param>
/// <param name="Address">The sphere instance's simulated address.</param>
public readonly record struct SphereAssignment(int Position, uint Address);

/// <summary>
/// The heap at a load's cutoff.
/// </summary>
/// <param name="Top">The highest end of anything the load had allocated. The whole footprint above it is memory no live object uses.</param>
/// <param name="Cursor">The cursor.</param>
/// <param name="Depth">The depth.</param>
public readonly record struct LandingHeap(uint Top, uint Cursor, int Depth);

/// <summary>
/// One field of the footprint, resolved.
/// </summary>
/// <param name="Word">The field.</param>
/// <param name="Address">The field's simulated address.</param>
/// <param name="Region">What its first byte lies in.</param>
/// <param name="Original">The bytes there before the write, or <see langword="null"/> when nothing holds them.</param>
/// <param name="IsVolatile">Whether the game rebuilds these bytes every frame, so a capture can't say what a later frame holds.</param>
/// <param name="Name">What the block it lies in holds there, or <see langword="null"/> when it lies in no live block.</param>
public readonly record struct LandingWord(FootprintWord Word, uint Address, LandingRegion Region, OriginalBytes? Original, bool IsVolatile, RegionName? Name);

/// <summary>
/// A field the write puts bytes on: a named field, a run of bytes no layout names, or a run of memory outside every
/// live block.
/// </summary>
/// <param name="Address">The field's first byte. A named field starts where its layout says, which may be before the first written byte.</param>
/// <param name="Size">The field's size: a named field's whole size, or the run's.</param>
/// <param name="Region">What the field's first byte lies in.</param>
/// <param name="Name">
/// What the block holds there, at the field's first byte, or <see langword="null"/> outside every live block. A named
/// field's name is its <see cref="RegionName.Piece"/>.
/// </param>
/// <param name="Writes">The parts of the written words that land on the field, in address order.</param>
public sealed record LandingField(uint Address, uint Size, LandingRegion Region, RegionName? Name, IReadOnlyList<FieldWrite> Writes)
{
    /// <summary>
    /// Whether the write covers every byte of the field.
    /// </summary>
    public bool IsWhole => Writes.Sum(static write => write.Length) == Size;

    /// <summary>
    /// How the game reads the field's bytes: <see cref="ValueKind.Bytes"/> where nothing names them.
    /// </summary>
    public ValueKind Kind => Name switch
    {
        LookupEntryName { IsPointer: false } => ValueKind.AssetId,
        LookupEntryName or PointerEntryName => ValueKind.Address,
        { InField.Field.Kind: var kind } => kind,
        _ => ValueKind.Bytes,
    };
}

/// <summary>
/// The bytes of one written word that land on a field.
/// </summary>
/// <param name="Word">The word.</param>
/// <param name="WordOffset">The offset in the word of the first byte that lands on the field.</param>
/// <param name="FieldOffset">The offset in the field it lands at.</param>
/// <param name="Length">How many bytes land.</param>
public readonly record struct FieldWrite(FootprintWord Word, uint WordOffset, uint FieldOffset, uint Length)
{
    /// <summary>
    /// The bytes that land, little-endian.
    /// </summary>
    public IReadOnlyList<byte> Bytes
    {
        get
        {
            byte[] word = new byte[sizeof(uint)];
            BinaryPrimitives.WriteUInt32LittleEndian(word, Word.Written ?? 0);
            return word[(int)WordOffset..(int)(WordOffset + Length)];
        }
    }
}

/// <summary>
/// The bytes a field held before the write. They are as the recording's run held them, so a pointer among them is in that
/// run's frame, not the simulation's, unless they come from the <see cref="ByteSource.Allocator"/>.
/// </summary>
/// <param name="Value">The field's value, little-endian.</param>
/// <param name="Source">Where the bytes came from.</param>
/// <param name="RecordedAddress">
/// The field's address in the recording's run, which is the reference to the bytes, or <see langword="null"/> for bytes
/// no recording holds, from the <see cref="ByteSource.Allocator"/>.
/// </param>
public readonly record struct OriginalBytes(uint Value, ByteSource Source, uint? RecordedAddress);

/// <summary>
/// Where a field's original bytes came from.
/// </summary>
public enum ByteSource
{
    /// <summary>
    /// The load's capture: live memory at the cutoff.
    /// </summary>
    Capture,

    /// <summary>
    /// The archive layer's image on disc, which lacks anything the game fixes up at load time.
    /// </summary>
    Disk,

    /// <summary>
    /// The allocation: a block's header record, which holds what the allocator wrote for the simulated block.
    /// </summary>
    Allocator,
}
