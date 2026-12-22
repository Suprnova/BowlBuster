using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Landings;

public class LandingMemoryTests
{
    private const uint Simulated = 0x900000;
    private const uint Recorded = 0x500000;
    private const uint UnnamedCaller = 0x123456;
    private const uint PoolSize = 72_588;
    private const uint PoolMatrixBytes = 0x5100;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly LayerId Layer = new("TARG", 0);

    private static PlacedBlock Block(uint address, uint size, uint caller = UnnamedCaller, LayerId? layer = null) =>
        new(0, 0, address - 0xC, address, size, new AllocRequest(size, 16, Recorded + (address - Simulated), caller, layer));

    private static LandingMemory Memory(ILoadCapture? capture, ILayerSource? layers, params PlacedBlock[] live) =>
        new(new OriginalBytesReader(Platform, layers), new RegionNamer(Platform, layers), live, [new LoadContext(capture, [])]);

    private static byte[] Captured(uint address, int length) =>
        [.. Enumerable.Range(0, length).Select(index => FakeCapture.ByteAt(address + (uint)index))];

    [Fact]
    public void Read_InALiveBlock_ReadsTheCaptureAtTheRecordedAddress()
    {
        LandingMemory memory = Memory(new FakeCapture(0x800000), null, Block(Simulated, 0x100));
        byte[] bytes = new byte[8];

        ByteSource? source = memory.Read(Simulated + 0x10, bytes);

        Assert.Equal(ByteSource.Capture, source);
        Assert.Equal(Captured(Recorded + 0x10, 8), bytes);
    }

    [Fact]
    public void Read_NoCaptureButALayer_ComesFromDisk()
    {
        LandingMemory memory = Memory(null, new ConstantLayers(), Block(Simulated, 0x100, Platform.Sites.ArchiveLayer, Layer));
        byte[] bytes = new byte[2];

        ByteSource? source = memory.Read(Simulated + 0x10, bytes);

        Assert.Equal(ByteSource.Disk, source);
        Assert.Equal([ConstantLayers.Value, ConstantLayers.Value], bytes);
    }

    [Theory]
    [InlineData(Simulated + 0xFE)]
    [InlineData(Simulated + 0x100)]
    [InlineData(Simulated - 14)]
    public void Read_NotWhollyInALiveBlock_IsNull(uint address)
    {
        LandingMemory memory = Memory(new FakeCapture(0x800000), null, Block(Simulated, 0x100));

        Assert.Null(memory.Read(address, new byte[4]));
    }

    [Theory]
    [InlineData(0u, new byte[] { 0x00, 0x02, 0x90, 0x00 })]
    [InlineData(4u, new byte[] { 0x40, 0x01, 0x00, 0x00 })]
    [InlineData(8u, new byte[] { 0x10, 0x00, 0x00, 0x00 })]
    [InlineData(6u, new byte[] { 0x00, 0x00, 0x10, 0x00 })]
    public void Read_InABlocksHeader_IsWhatTheAllocatorWrote(uint offset, byte[] expected)
    {
        PlacedBlock block = Block(Simulated + 0x200, 0x140);
        LandingMemory memory = Memory(new FakeCapture(0x800000), null, Block(Simulated, 0x100), block);
        byte[] bytes = new byte[4];

        ByteSource? source = memory.Read(block.Header + offset, bytes);

        Assert.Equal(ByteSource.Allocator, source);
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData(0u, 16)]
    [InlineData(0x40u, 0x40)]
    public void Read_AHeadersAlignment_IsRaisedToTheHeapsDefault(uint asked, byte expected)
    {
        PlacedBlock block = new(0, 0, Simulated - 0xC, Simulated, 0x100, new AllocRequest(0x100, asked, Recorded, UnnamedCaller));
        byte[] bytes = new byte[1];

        Memory(null, null, block).Read(block.Header + 8, bytes);

        Assert.Equal([expected], bytes);
    }

    [Theory]
    [InlineData(0x1F3u)]
    [InlineData(0x1FEu)]
    [InlineData(0x300u)]
    public void Read_NotWhollyInAHeader_IsNull(uint offset)
    {
        LandingMemory memory = Memory(new FakeCapture(0x800000), null, Block(Simulated, 0x100), Block(Simulated + 0x200, 0x100));

        Assert.Null(memory.Read(Simulated + offset, new byte[4]));
    }

    [Fact]
    public void Read_NothingHoldsTheBytes_IsNull() =>
        Assert.Null(Memory(null, null, Block(Simulated, 0x100)).Read(Simulated, new byte[4]));

    [Fact]
    public void Read_APoolsMatrices_IsNullAndVolatile()
    {
        LandingMemory memory = Memory(new FakeCapture(0x800000), null, Block(Simulated, PoolSize, Platform.Sites.ModelPool));

        Assert.Null(memory.Read(Simulated + PoolMatrixBytes - 2, new byte[4]));
        Assert.True(memory.IsVolatile(Simulated));
        Assert.False(memory.IsVolatile(Simulated + PoolMatrixBytes));
    }

    [Fact]
    public void BlockAt_BetweenTwoBlocks_IsNull()
    {
        LandingMemory memory = Memory(null, null, Block(Simulated, 0x100), Block(Simulated + 0x200, 0x100));

        Assert.Equal((Simulated, (uint?)null, Simulated + 0x200), (memory.BlockAt(Simulated + 0xFF)?.Address, memory.BlockAt(Simulated + 0x100)?.Address, memory.BlockAt(Simulated + 0x200)?.Address));
    }

    [Fact]
    public void Name_InABlockNoLayoutNames_IsAnUnknownRegionByItsCaller() =>
        Assert.Equal(new UnknownRegionName(UnnamedCaller), Memory(null, null, Block(Simulated, 0x100)).Name(Simulated + 0x24));

    [Fact]
    public void Name_OutsideEveryBlock_IsNull() =>
        Assert.Null(Memory(null, null, Block(Simulated, 0x100)).Name(Simulated + 0x100));

    private sealed class ConstantLayers : ILayerSource
    {
        public const byte Value = 0xA5;

        public bool TryRead(LayerId layer, uint blockSize, uint offset, Span<byte> destination)
        {
            destination.Fill(Value);
            return true;
        }

        public RegionName? Name(LayerId layer, uint blockSize, uint offset) => null;

        public IReadOnlyList<AssetRef>? DirectoryOf(string archive) => null;

        public AssetRef? FindAsset(IReadOnlyList<string> archives, uint id) => null;
    }
}
