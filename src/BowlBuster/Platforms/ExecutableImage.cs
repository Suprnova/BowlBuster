namespace BowlBuster.Platforms;

/// <summary>
/// Where the executable's code and data lie in memory: the code first, then the data up to the end.
/// </summary>
/// <param name="CodeStart">The first byte of code.</param>
/// <param name="DataStart">The first byte of data, which starts with the vtables.</param>
/// <param name="End">The first byte past the zero-initialised data.</param>
public readonly record struct ExecutableImage(uint CodeStart, uint DataStart, uint End)
{
    /// <summary>
    /// Tells whether an address is in the executable's code.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether it is.</returns>
    public bool IsCode(uint address) => address >= CodeStart && address < DataStart;

    /// <summary>
    /// Tells whether an address is in the executable's data.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether it is.</returns>
    public bool IsData(uint address) => address >= DataStart && address < End;
}
