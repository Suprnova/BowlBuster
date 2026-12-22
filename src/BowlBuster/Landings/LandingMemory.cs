using BowlBuster.Recordings;

namespace BowlBuster.Landings;

/// <summary>
/// A load's live memory at its cutoff, as a landing sees it: the original bytes and the names of every live block, at
/// the simulation's addresses.
/// </summary>
/// <remarks>
/// It holds the live blocks as they stood when the landing was resolved, so it stays true while the simulation goes on.
/// Original bytes come from each block's own load: its capture, then the archive layer on disc.
/// </remarks>
public sealed class LandingMemory
{
    private readonly OriginalBytesReader reader;
    private readonly RegionNamer namer;
    private readonly IReadOnlyList<PlacedBlock> live;
    private readonly IReadOnlyList<LoadContext> loads;

    internal LandingMemory(OriginalBytesReader reader, RegionNamer namer, IReadOnlyList<PlacedBlock> live, IReadOnlyList<LoadContext> loads)
    {
        this.reader = reader;
        this.namer = namer;
        this.live = live;
        this.loads = loads;
    }

    /// <summary>
    /// Finds the live block that holds an address.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The block, or <see langword="null"/> when no live block holds it.</returns>
    public PlacedBlock? BlockAt(uint address)
    {
        int index = LastAtOrBelow(address);

        return index >= 0 && address < live[index].End ? live[index] : null;
    }

    /// <summary>
    /// Finds where an address of a load's recorded run lies in the simulation, as a pointer among that load's original
    /// bytes holds it.
    /// </summary>
    /// <param name="recorded">The address in the recording's run.</param>
    /// <param name="position">The position in the chain of the load whose run the address is from.</param>
    /// <returns>The simulated address, or <see langword="null"/> when none of the load's live blocks held it.</returns>
    public uint? FromRecorded(uint recorded, int position) => live
        .Where(block => block.Position == position && recorded >= block.Request.Address && recorded - block.Request.Address < block.Size)
        .Select(block => (uint?)(block.Address + (recorded - block.Request.Address)))
        .FirstOrDefault();

    /// <summary>
    /// Finds what a word among the original bytes holds in the simulation, when the game reads it as a pointer.
    /// </summary>
    /// <remarks>
    /// A pointer into one of its load's own blocks moves with the block. Every other value stays as the recording's run
    /// held it: a pointer into the executable or the heap below the load, and a word of an archive layer that is still what
    /// the file holds, whatever it looks like.
    /// </remarks>
    /// <param name="holder">The simulated address of the word.</param>
    /// <param name="value">The word's original value.</param>
    /// <returns>
    /// The value, or <see langword="null"/> when it can't be told from file data because there are no archives on disc to
    /// compare it with.
    /// </returns>
    public uint? Follow(uint holder, uint value)
    {
        if (BlockAt(holder) is not { } block || FromRecorded(value, block.Position) is not { } moved) return value;

        return reader.IsFileData(block, holder - block.Address, value) switch
        {
            true => value,
            false => moved,
            null => null,
        };
    }

    /// <summary>
    /// Reads original bytes. The bytes must lie in one live block, in bytes the game doesn't rebuild every frame, or in one
    /// block's header record.
    /// </summary>
    /// <param name="address">The first byte's address.</param>
    /// <param name="destination">Where to put the bytes; its length is how many to read.</param>
    /// <returns>Where the bytes came from, or <see langword="null"/> when they can't be read.</returns>
    public ByteSource? Read(uint address, Span<byte> destination)
    {
        if (BlockAt(address) is not { } block) return ReadHeader(address, destination);

        uint offset = address - block.Address;

        for (uint at = 0; at < destination.Length; at++)
            if (reader.IsVolatile(block, offset + at)) return null;

        return reader.Read(block, offset, destination, loads[block.Position].Capture);
    }

    /// <summary>
    /// Tells whether the game rebuilds the byte at an address every frame.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns><see langword="true"/> when a live block holds it and rebuilds it every frame.</returns>
    public bool IsVolatile(uint address) => BlockAt(address) is { } block && reader.IsVolatile(block, address - block.Address);

    /// <summary>
    /// The live blocks, in address order.
    /// </summary>
    internal IReadOnlyList<PlacedBlock> Live => live;

    /// <summary>
    /// The capture of a load, which holds its blocks where its recorded run had them.
    /// </summary>
    internal ILoadCapture? CaptureOf(int position) => loads[position].Capture;

    /// <summary>
    /// Finds the latest live block a load allocated at a site.
    /// </summary>
    internal AllocRequest? RequestAt(uint caller, int position) => live
        .Where(block => block.Position == position && block.Request.Caller == caller)
        .Select(static block => block.Request)
        .LastOrDefault();

    /// <summary>
    /// Whether the archives on disc are there to find assets in.
    /// </summary>
    public bool HasAssets => namer.HasAssets;

    /// <summary>
    /// Finds an asset by its ID in the archives of a load, then in those the game loaded at boot.
    /// </summary>
    /// <param name="id">The asset's ID.</param>
    /// <param name="position">The position in the chain of the load.</param>
    /// <returns>The asset, or <see langword="null"/> when none of the archives has it, or there are none to look in.</returns>
    public AssetRef? FindAsset(uint id, int position) => namer.FindAsset(id, loads[position]);

    /// <summary>
    /// Names what a live block holds at an address.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The name, or <see langword="null"/> when no live block holds it.</returns>
    public RegionName? Name(uint address) => BlockAt(address) is { } block
        ? namer.Name(new LandingRegion(RegionKind.Block, block, address - block.Address), loads[block.Position], live)
        : null;

    private ByteSource? ReadHeader(uint address, Span<byte> destination)
    {
        int next = LastAtOrBelow(address) + 1;

        return next < live.Count && address >= live[next].Header ? reader.ReadHeader(live[next], address - live[next].Header, destination) : null;
    }

    private int LastAtOrBelow(uint address)
    {
        int low = 0;
        int high = live.Count - 1;

        while (low <= high)
        {
            int middle = low + ((high - low) / 2);

            if (live[middle].Address <= address) low = middle + 1;
            else high = middle - 1;
        }

        return high;
    }
}
