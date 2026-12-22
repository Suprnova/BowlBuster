using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;
using EvilHop.Assets;

namespace BowlBuster.Tests.Landings;

public class NamingContextTests
{
    private const uint Address = 0x100000;
    private const uint AssetId = 0x1234;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly uint DirectorySize = 2 * Platform.Live.DirectoryRecord.Size;
    private static readonly AssetRef Asset = new(AssetId, "asset", typeof(CounterAsset));

    private readonly CountingLayers layers = new();

    private NamingContext Context(params string[] archives) => new(layers, new LoadContext(null, archives), [], ["boot"]);

    private static PlacedBlock Block(uint address, uint size, uint caller) =>
        new(0, 0, address - 0xC, address, size, new AllocRequest(size, 0x10, address, caller));

    [Theory]
    [InlineData(AssetId, 1)]
    [InlineData(0x5678u, 2)]
    public void FindAsset_TheSameIdAgain_AsksTheDiscNoMore(uint id, int lookups)
    {
        NamingContext context = Context("scene");

        AssetRef? first = context.FindAsset(id);
        AssetRef? second = context.FindAsset(id);

        Assert.Equal(id is AssetId ? Asset : null, first);
        Assert.Equal(first, second);
        Assert.Equal(lookups, layers.Lookups);
    }

    [Fact]
    public void Name_EveryWordOfADirectory_LooksForItsArchiveOnce()
    {
        RegionNamer namer = new(Platform, layers);
        PlacedBlock block = Block(Address, DirectorySize, Platform.Sites.ArchiveLayer);
        NamingContext context = namer.ContextOf(new LoadContext(null, ["scene"]), [block]);

        RegionName[] names = [.. Offsets(block).Select(offset => namer.Name(block, offset, context))];

        Assert.All(names, static name => Assert.IsType<AssetDirectoryName>(name));
        Assert.Equal(1, layers.Directories);
    }

    [Fact]
    public void Name_TwoBlocksInOneContext_KeepTheirOwnAnswers()
    {
        RegionNamer namer = new(Platform, layers);
        PlacedBlock directory = Block(Address, DirectorySize, Platform.Sites.ArchiveLayer);
        PlacedBlock other = Block(Address + 0x1000, 3 * DirectorySize, Platform.Sites.ArchiveLayer);
        NamingContext context = namer.ContextOf(new LoadContext(null, ["scene"]), [directory, other]);

        Assert.IsType<AssetDirectoryName>(namer.Name(directory, 0, context));
        Assert.IsType<UnknownRegionName>(namer.Name(other, 0, context));
    }

    private static IEnumerable<uint> Offsets(PlacedBlock block) => Enumerable.Range(0, (int)(block.Size / sizeof(uint))).Select(static word => (uint)word * sizeof(uint));

    private sealed class CountingLayers : ILayerSource
    {
        public int Lookups { get; private set; }

        public int Directories { get; private set; }

        public bool TryRead(LayerId layer, uint blockSize, uint offset, Span<byte> destination) => false;

        public RegionName? Name(LayerId layer, uint blockSize, uint offset) => null;

        public AssetRef? FindAsset(IReadOnlyList<string> archives, uint id)
        {
            Lookups++;
            return id is AssetId ? Asset : null;
        }

        public IReadOnlyList<AssetRef>? DirectoryOf(string archive)
        {
            Directories++;
            return [Asset, Asset];
        }
    }
}
