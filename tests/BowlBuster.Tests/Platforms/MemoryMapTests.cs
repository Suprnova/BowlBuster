using BowlBuster.Platforms;

namespace BowlBuster.Tests.Platforms;

public class MemoryMapTests
{
    private static readonly MemoryMap Map = new(
    [
        new(0x1000, 0x2000, MemoryAccess.ReadOnly),
        new(0x2000, 0x3000, MemoryAccess.Writable),
        new(0x3000, 0x4000, MemoryAccess.Varies),
        new(0xFFFFF000, 0xFFFFFFF0, MemoryAccess.Writable),
    ]);

    [Theory]
    [InlineData(0x2000u, 0x1000u, true, true)]
    [InlineData(0x1FF8u, 0x10u, true, false)]
    [InlineData(0x2FF8u, 0x10u, null, null)]
    [InlineData(0x3FF8u, 0x10u, false, false)]
    [InlineData(0x0FFFu, 1u, false, false)]
    [InlineData(0x1800u, 0x2000u, null, false)]
    [InlineData(0xFFFFFFE8u, 0x20u, false, false)]
    public void CanReadAndWrite_ARun_NeedsEveryByte(uint address, uint length, bool? canRead, bool? canWrite) =>
        Assert.Equal((canRead, canWrite), (Map.CanRead(address, length), Map.CanWrite(address, length)));

    [Fact]
    public void XboxNtscU_ItsRanges_AreInOrderAndCoverTheHeapAndTheImagesData()
    {
        PlatformProfile xbox = PlatformProfile.XboxNtscU;

        Assert.All(xbox.Memory.Ranges.Zip(xbox.Memory.Ranges.Skip(1)), static pair => Assert.True(pair.First.End <= pair.Second.Start));
        Assert.True(xbox.Memory.CanWrite(0x5C0030, xbox.Heap0.Size));
        Assert.True(xbox.Memory.CanRead(xbox.Image.DataStart, xbox.Image.End - xbox.Image.DataStart));
    }

    [Theory]
    [InlineData(0x40833333u)]
    [InlineData(0x3F800000u)]
    [InlineData(0u)]
    public void XboxNtscU_AFloatOrNull_IsNeverMapped(uint address) =>
        Assert.False(PlatformProfile.XboxNtscU.Memory.CanRead(address, 4));
}
