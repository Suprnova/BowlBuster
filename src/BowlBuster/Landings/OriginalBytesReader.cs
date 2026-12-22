using BowlBuster.Platforms;
using BowlBuster.Recordings;
using System.Buffers.Binary;

namespace BowlBuster.Landings;

/// <summary>
/// Reads what a field held before the stale write.
/// </summary>
/// <remarks>
/// A capture is addressed as its own run saw it, so a block is read at its recorded address plus the offset, and one
/// capture serves a load at every shift. Bytes the capture doesn't hold come from the archive layer on disc.
/// <para>
/// Only a live block and its header record have original bytes. The header is what the allocator wrote for the simulated
/// block, so it is computed rather than read from a run whose block lay elsewhere. A gap's size depends on the phase, and
/// its bytes are stale memory, while memory above the heap isn't in a capture at all. A word that runs past its block's
/// end, or its header's, has no original bytes either.
/// </para>
/// <para>
/// The bone matrices of a model are rebuilt every frame, so a capture from the first frame doesn't hold what a later
/// frame will. They are never read from one.
/// </para>
/// </remarks>
/// <param name="profile">The platform's constants.</param>
/// <param name="layers">The archive layers on disc, or <see langword="null"/> when there are none to read.</param>
public sealed class OriginalBytesReader(PlatformProfile profile, ILayerSource? layers)
{
    /// <summary>
    /// Reads a field's original bytes.
    /// </summary>
    /// <param name="region">What the field's first byte lies in.</param>
    /// <param name="word">The field.</param>
    /// <param name="capture">The capture of the load that placed the block, if it has one.</param>
    /// <returns>The bytes, or <see langword="null"/> when nothing holds them, and whether the game rebuilds them every frame.</returns>
    public (OriginalBytes? Original, bool IsVolatile) Read(LandingRegion region, FootprintWord word, ILoadCapture? capture)
    {
        if (region is not { Kind: RegionKind.Block or RegionKind.Header, Block: { } block }) return (null, false);

        Span<byte> bytes = stackalloc byte[sizeof(uint)];

        if (region.Kind is RegionKind.Header)
        {
            return ReadHeader(block, region.Offset, bytes[..word.Size]) is { } computed
                ? (new OriginalBytes(BinaryPrimitives.ReadUInt32LittleEndian(bytes), computed, null), false)
                : (null, false);
        }

        if (IsVolatile(block, region.Offset)) return (null, true);

        return Read(block, region.Offset, bytes[..word.Size], capture) is { } source
            ? (new OriginalBytes(BinaryPrimitives.ReadUInt32LittleEndian(bytes), source, block.Request.Address + region.Offset), false)
            : (null, false);
    }

    /// <summary>
    /// Reads a block's original bytes at an offset: from the capture, else from the archive layer on disc.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="offset">The offset in the block.</param>
    /// <param name="destination">Where to put the bytes; its length is how many to read.</param>
    /// <param name="capture">The capture of the load that placed the block, if it has one.</param>
    /// <returns>Where the bytes came from, or <see langword="null"/> when they run past the block's end or nothing holds them.</returns>
    public ByteSource? Read(PlacedBlock block, uint offset, Span<byte> destination, ILoadCapture? capture)
    {
        if ((ulong)offset + (uint)destination.Length > block.Size) return null;

        if (capture?.TryRead(block.Request.Address + offset, destination) is true) return ByteSource.Capture;

        return block.Request.Layer is { } layer && layers?.TryRead(layer, block.Size, offset, destination) is true ? ByteSource.Disk : null;
    }

    /// <summary>
    /// Computes the bytes of a block's header record, which holds the block's address, its size with every grow, and its
    /// alignment.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="offset">The offset in the header.</param>
    /// <param name="destination">Where to put the bytes; its length is how many to read.</param>
    /// <returns><see cref="ByteSource.Allocator"/>, or <see langword="null"/> when the bytes run past the header's end.</returns>
    public ByteSource? ReadHeader(PlacedBlock block, uint offset, Span<byte> destination)
    {
        if ((ulong)offset + (uint)destination.Length > profile.Heap0.HeaderAllowance) return null;

        Span<byte> header = stackalloc byte[3 * sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(header, block.Address);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], block.Size);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], Math.Max(block.Request.Alignment, profile.Heap0.DefaultAlignment));
        header.Slice((int)offset, destination.Length).CopyTo(destination);
        return ByteSource.Allocator;
    }

    /// <summary>
    /// Tells whether a word of a block is still what an archive's file holds, so it is data however much it looks like a
    /// pointer.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="offset">The offset in the block.</param>
    /// <param name="value">The word's value, little-endian.</param>
    /// <returns>
    /// Whether the block is an archive layer with that word on disc, or <see langword="null"/> when there are no archives
    /// to compare the layer with.
    /// </returns>
    public bool? IsFileData(PlacedBlock block, uint offset, uint value)
    {
        if (block.Request.Layer is not { } layer) return false;
        if (layers is null) return null;

        Span<byte> file = stackalloc byte[sizeof(uint)];
        return layers.TryRead(layer, block.Size, offset, file) && BinaryPrimitives.ReadUInt32LittleEndian(file) == value;
    }

    /// <summary>
    /// Tells whether the game rebuilds a block's bytes every frame at an offset, so a capture can't say what a later frame
    /// holds there.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="offset">The offset in the block.</param>
    /// <returns><see langword="true"/> for a model's bone matrices.</returns>
    public bool IsVolatile(PlacedBlock block, uint offset)
    {
        ModelPoolProfile pools = profile.Pools;

        if (block.Request.Caller == profile.Sites.ModelInstance) return offset + pools.InstanceSize < block.Size;

        return block.Request.Caller == profile.Sites.ModelPool
            && pools.ShapeOfSize(block.Size) is { } shape
            && offset < pools.MatrixBytes(shape);
    }
}

