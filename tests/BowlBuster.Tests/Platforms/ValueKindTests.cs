using BowlBuster.Platforms;
using EvilHop.Assets;

namespace BowlBuster.Tests.Platforms;

public class ValueKindTests
{
    private static readonly PlatformProfile Xbox = PlatformProfile.XboxNtscU;

    public static TheoryData<FieldKind> EvilHopKinds => [.. Enum.GetValues<FieldKind>()];

    private static IEnumerable<(string Owner, LiveField Field)> AllFields() =>
    [
        .. Xbox.Live.Types.SelectMany(static type => type.Fields.Select(field => (type.Name, field))),
        .. Xbox.Live.DirectoryRecord.Fields.Select(static field => ("directory record", field)),
        .. Xbox.Scene.Scene.Fields.Select(static field => ("zScene", field)),
        .. Xbox.Scene.WalkRecord.Fields.Select(static field => ("walk record", field)),
        .. Xbox.Scene.RecordArrays.SelectMany(static array => array.Record.Fields.Select(field => (array.Name, field))),
        .. Xbox.Pools.HeaderFields.Select(static field => ("pool header", field)),
        .. Xbox.Pools.InstanceFields.Select(static field => ("model instance", field)),
    ];

    [Theory]
    [MemberData(nameof(EvilHopKinds))]
    public void From_EveryEvilHopKind_IsTheKindOfTheSameName(FieldKind kind) =>
        Assert.Equal(kind.ToString(), ValueKinds.From(kind).ToString());

    [Theory]
    [InlineData(ValueKind.U8, 1u)]
    [InlineData(ValueKind.S16, 2u)]
    [InlineData(ValueKind.F32, 4u)]
    [InlineData(ValueKind.Address, 4u)]
    [InlineData(ValueKind.Vector3, 12u)]
    [InlineData(ValueKind.Rgb24, 3u)]
    [InlineData(ValueKind.Rgba, 16u)]
    public void ValueSize_AFixedSizeKind_IsItsOwnSize(ValueKind kind, uint size) => Assert.Equal(size, kind.ValueSize(0x40));

    [Theory]
    [InlineData(ValueKind.Flags)]
    [InlineData(ValueKind.Enum)]
    public void ValueSize_FlagsAndEnums_AreTheWholeField(ValueKind kind) => Assert.Equal(2u, kind.ValueSize(2));

    [Fact]
    public void XboxFields_Sizes_AreWholeNumbersOfTheirKindsValues() =>
        Assert.All(AllFields(), static field => Assert.True(field.Field.Size % field.Field.Kind.ValueSize(field.Field.Size) is 0, $"{field.Owner}.{field.Field.Name}"));

    [Fact]
    public void XboxFields_Values_AreAnEnumExactlyWhereTheKindNamesValues() =>
        Assert.All(AllFields(), static field => Assert.True(
            field.Field.Kind switch
            {
                ValueKind.Enum => field.Field.Values?.IsEnum is true,
                ValueKind.Flags => field.Field.Values?.IsEnum is not false,
                _ => field.Field.Values is null,
            },
            $"{field.Owner}.{field.Field.Name}"));

    [Fact]
    public void XboxBaseFlags_AreNamedByTheLiveBits() =>
        Assert.Equal(typeof(LiveBaseBits), Xbox.Live.Find(0x11)!.Fields.Single(static field => field.Name == "baseFlags").Values);
}
