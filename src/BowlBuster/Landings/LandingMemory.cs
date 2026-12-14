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
        int low = 0;
        int high = live.Count - 1;

        while (low <= high)
        {
            int middle = low + ((high - low) / 2);

            if (live[middle].Address <= address) low = middle + 1;
            else high = middle - 1;
        }

        return high >= 0 && address < live[high].End ? live[high] : null;
    }

    /// <summary>
    /// Reads original bytes. The bytes must lie in one live block, in bytes the game doesn't rebuild every frame.
    /// </summary>
    /// <param name="address">The first byte's address.</param>
    /// <param name="destination">Where to put the bytes; its length is how many to read.</param>
    /// <returns>Where the bytes came from, or <see langword="null"/> when they can't be read.</returns>
    public ByteSource? Read(uint address, Span<byte> destination)
    {
        if (BlockAt(address) is not { } block) return null;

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
    /// Names what a live block holds at an address.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The name, or <see langword="null"/> when no live block holds it.</returns>
    public RegionName? Name(uint address) => BlockAt(address) is { } block
        ? namer.Name(new LandingRegion(RegionKind.Block, block, address - block.Address), loads[block.Position], live)
        : null;
}
