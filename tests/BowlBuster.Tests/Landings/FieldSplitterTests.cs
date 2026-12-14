using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;

namespace BowlBuster.Tests.Landings;

public class FieldSplitterTests
{
    private const uint BlockAddress = 0x1000;
    private const uint ObjectSize = 0x80;
    private const uint Written = 0x40833333;

    private static readonly LiveField Count = new("count", 0x10, 4, ValueKind.U32);
    private static readonly LiveField Kind = new("kind", 0x18, 1, ValueKind.U8);
    private static readonly LiveField Level = new("level", 0x19, 1, ValueKind.U8);
    private static readonly LiveField State = new("state", 0x1A, 2, ValueKind.Flags);
    private static readonly LiveField Position = new("position", 0x20, 0xC, ValueKind.Vector3);
    private static readonly LiveField Table = new("table", 0x40, 0x30, ValueKind.Bytes);
    private static readonly LiveType Widget = new(0x42, "WIDG", ObjectSize, [Count, Kind, Level, State, Position, Table]);
    private static readonly PlacedBlock Block = new(0, 0, BlockAddress - 0xC, BlockAddress, 2 * ObjectSize, new AllocRequest(2 * ObjectSize, 16, 0x500000, 0x123456, null));

    private static (LandingRegion Region, RegionName? Name) At(uint address)
    {
        if (address < BlockAddress || address >= Block.End) return (new LandingRegion(RegionKind.AboveHeap, null, 0), null);

        uint offset = address - BlockAddress;
        uint inObject = offset % ObjectSize;

        return (new LandingRegion(RegionKind.Block, Block, offset), new LiveObjectName(Widget, (int)(offset / ObjectSize), null, null, inObject, Widget.FieldAt(inObject)));
    }

    private static IReadOnlyList<LandingField> Split(uint sphere, params FootprintWord[] words) => FieldSplitter.Split(sphere, words, At);

    private static LiveObjectName NameAt(uint offsetInObject, int element = 0) =>
        new(Widget, element, null, null, offsetInObject, Widget.FieldAt(offsetInObject));

    [Fact]
    public void Split_AWordAcrossThreeFields_GivesEachItsBytes()
    {
        FootprintWord word = new(0x18, 4, Written);

        IReadOnlyList<LandingField> fields = Split(BlockAddress, word);

        Assert.Equal([Kind, Level, State], fields.Select(static field => Assert.IsType<LiveObjectName>(field.Name).Field));
        Assert.Equal([[(byte)0x33], [(byte)0x33], [(byte)0x83, (byte)0x40]], fields.Select(static field => field.Writes.Single().Bytes));
        Assert.All(fields, static field => Assert.True(field.IsWhole));
    }

    [Fact]
    public void Split_AFieldUnderThreeWords_IsOneWholeField()
    {
        FootprintWord[] words = [new(0x20, 4, Written), new(0x24, 4, Written), new(0x28, 4, Written)];

        LandingField field = Assert.Single(Split(BlockAddress, words));

        Assert.Equal((BlockAddress + 0x20, 0xCu, (RegionName)NameAt(0x20)), (field.Address, field.Size, field.Name));
        Assert.Equal([0u, 4u, 8u], field.Writes.Select(static write => write.FieldOffset));
        Assert.True(field.IsWhole);
    }

    [Fact]
    public void Split_TwoWordsApartInOneField_JoinAsOnePartialField()
    {
        FootprintWord[] words = [new(0x38, 4, 0), new(0x58, 4, Written)];

        LandingField field = Assert.Single(Split(BlockAddress + 0x08, words));

        Assert.Equal((BlockAddress + 0x40, Table.Size), (field.Address, field.Size));
        Assert.Equal([(0u, 0u), (0x20u, Written)], field.Writes.Select(static write => (write.FieldOffset, write.Word.Written!.Value)));
        Assert.False(field.IsWhole);
    }

    [Fact]
    public void Split_AWordInsideAWiderField_StartsTheFieldWhereTheLayoutDoes()
    {
        LandingField field = Assert.Single(Split(BlockAddress, new FootprintWord(0x12, 2, Written)));

        Assert.Equal((BlockAddress + 0x10, 4u, 2u), (field.Address, field.Size, field.Writes.Single().FieldOffset));
        Assert.Equal(new LandingRegion(RegionKind.Block, Block, 0x10), field.Region);
    }

    [Fact]
    public void Split_UnnamedBytesBeforeAField_AreOneRunThenTheField()
    {
        IReadOnlyList<LandingField> fields = Split(BlockAddress, new FootprintWord(0x16, 4, Written));

        Assert.Equal([(BlockAddress + 0x16, 2u), (BlockAddress + 0x18, 1u), (BlockAddress + 0x19, 1u)], fields.Select(static field => (field.Address, field.Size)));
        Assert.Equal(NameAt(0x16), fields[0].Name);
    }

    [Fact]
    public void Split_UnnamedBytesOfTwoObjects_AreTwoRuns()
    {
        IReadOnlyList<LandingField> fields = Split(BlockAddress, new FootprintWord(ObjectSize - 2, 4, Written));

        Assert.Equal([NameAt(ObjectSize - 2), NameAt(0, 1)], fields.Select(static field => field.Name));
        Assert.All(fields, static field => Assert.Equal(2u, field.Size));
    }

    [Fact]
    public void Split_UnnamedBytesOfAdjacentWords_JoinIntoOneRun()
    {
        FootprintWord[] words = [new(0x2C, 4, Written), new(0x30, 4, Written)];

        LandingField field = Assert.Single(Split(BlockAddress, words));

        Assert.Equal((BlockAddress + 0x2C, 8u), (field.Address, field.Size));
    }

    [Fact]
    public void Split_AWordOutsideEveryBlock_IsOneUnnamedRun()
    {
        LandingField field = Assert.Single(Split(Block.End, new FootprintWord(0x38, 4, 0)));

        Assert.Equal((Block.End + 0x38, 4u, (RegionName?)null, RegionKind.AboveHeap), (field.Address, field.Size, field.Name, field.Region.Kind));
    }

    [Fact]
    public void Split_AWordRunningOutOfItsBlock_SplitsAtTheBlocksEnd()
    {
        IReadOnlyList<LandingField> fields = Split(Block.End - 0x3A, new FootprintWord(0x38, 4, 0));

        Assert.Equal([RegionKind.Block, RegionKind.AboveHeap], fields.Select(static field => field.Region.Kind));
    }

    [Fact]
    public void Split_WordsTheWriteOnlyReads_AreLeftOut() =>
        Assert.Empty(Split(BlockAddress, new FootprintWord(0x10, 4, null)));

    [Fact]
    public void Split_FieldsOutOfFootprintOrder_AreInAddressOrder()
    {
        FootprintWord[] words = [new(0x20, 4, Written), new(0x10, 4, 0)];

        IReadOnlyList<LandingField> fields = Split(BlockAddress, words);

        Assert.Equal([BlockAddress + 0x10, BlockAddress + 0x20], fields.Select(static field => field.Address));
    }

    [Fact]
    public void Bytes_PartOfAWord_AreItsLittleEndianBytes() =>
        Assert.Equal([(byte)0x83, (byte)0x40], new FieldWrite(new FootprintWord(0x58, 4, Written), 2, 0, 2).Bytes);
}
