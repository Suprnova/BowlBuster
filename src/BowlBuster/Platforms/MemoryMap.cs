namespace BowlBuster.Platforms;

/// <summary>
/// What the game can do with the bytes of a range of memory.
/// </summary>
public enum MemoryAccess
{
    /// <summary>Always mapped, for reading and writing.</summary>
    Writable,

    /// <summary>Always mapped, for reading only: a write faults.</summary>
    ReadOnly,

    /// <summary>Mapped at some times and not at others, as the allocators use it.</summary>
    Varies,
}

/// <summary>
/// A range of memory.
/// </summary>
/// <param name="Start">The first byte's address.</param>
/// <param name="End">The first address past the range.</param>
/// <param name="Access">What the game can do with its bytes.</param>
public readonly record struct MemoryRange(uint Start, uint End, MemoryAccess Access);

/// <summary>
/// Which memory is mapped while the game runs. Anything outside its ranges never is, so a read or a write there faults.
/// </summary>
/// <param name="Ranges">The ranges, in address order.</param>
public sealed record MemoryMap(IReadOnlyList<MemoryRange> Ranges)
{
    /// <summary>
    /// Tells whether the game can read a run of bytes.
    /// </summary>
    /// <param name="address">The first byte's address.</param>
    /// <param name="length">How many bytes.</param>
    /// <returns>Whether it can, or <see langword="null"/> when that depends on what is allocated.</returns>
    public bool? CanRead(uint address, uint length) => Allows(address, length, static _ => true);

    /// <summary>
    /// Tells whether the game can write a run of bytes.
    /// </summary>
    /// <param name="address">The first byte's address.</param>
    /// <param name="length">How many bytes.</param>
    /// <returns>Whether it can, or <see langword="null"/> when that depends on what is allocated.</returns>
    public bool? CanWrite(uint address, uint length) => Allows(address, length, static access => access is not MemoryAccess.ReadOnly);

    private bool? Allows(uint address, uint length, Func<MemoryAccess, bool> isAllowed)
    {
        ulong end = (ulong)address + length;
        bool varies = false;

        for (ulong at = address; at < end;)
        {
            MemoryRange range = Ranges.FirstOrDefault(range => at >= range.Start && at < range.End);
            if (range == default || !isAllowed(range.Access)) return false;

            varies |= range.Access is MemoryAccess.Varies;
            at = range.End;
        }

        return varies ? null : true;
    }
}
