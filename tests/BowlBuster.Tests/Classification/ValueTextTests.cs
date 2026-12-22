using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using EvilHop.Assets;
using System.Globalization;

namespace BowlBuster.Tests.Classification;

public class ValueTextTests
{
    private static readonly RuleTarget Target = new(new FieldOwner("scene", ["scene"], null, null, null), "field");

    private static string Print(Detail detail, LandingField field, byte[] value, bool hasDisc = true) =>
        new ValueText(TextFixture.Profile, TextFixture.Memory(hasDisc), detail).Value(TextFixture.Classified(field, Target, value));

    private static string Typed(ValueKind kind, IEnumerable<byte> value, Type? values = null)
    {
        byte[] bytes = [.. value];
        return Print(Detail.Brief, TextFixture.Field(kind, (uint)bytes.Length, values), bytes);
    }

    [Theory]
    [InlineData(ValueKind.U8, new byte[] { 0xFF }, "255")]
    [InlineData(ValueKind.U16, new byte[] { 0x33, 0x33 }, "13107")]
    [InlineData(ValueKind.U32, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, "4294967295")]
    [InlineData(ValueKind.S8, new byte[] { 0x80 }, "-128")]
    [InlineData(ValueKind.S16, new byte[] { 0xFF, 0x7F }, "32767")]
    [InlineData(ValueKind.S16, new byte[] { 0, 0x80 }, "-32768")]
    [InlineData(ValueKind.S32, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, "-1")]
    [InlineData(ValueKind.Rgb24, new byte[] { 255, 128, 0 }, "(255, 128, 0)")]
    [InlineData(ValueKind.Rgba32, new byte[] { 255, 128, 0, 7 }, "(255, 128, 0, 7)")]
    [InlineData(ValueKind.Address, new byte[] { 0, 0, 0, 0 }, "null")]
    [InlineData(ValueKind.Address, new byte[] { 0xA0, 0xEA, 0x16, 0 }, "0x0016EAA0")]
    [InlineData(ValueKind.BaseType, new byte[] { 0x11 }, "GRUP")]
    [InlineData(ValueKind.BaseType, new byte[] { 0xFE }, "0xFE")]
    [InlineData(ValueKind.Bytes, new byte[] { 0x83, 0x40 }, "0x4083")]
    [InlineData(ValueKind.Bytes, new byte[] { 0x33, 0x33, 0x83, 0x40, 0, 0, 0x80, 0x3F }, "0x40833333 0x3F800000")]
    public void Value_AKind_PrintsAsItsType(ValueKind kind, byte[] value, string expected) =>
        Assert.Equal(expected, Typed(kind, value));

    [Theory]
    [InlineData(0x3F800000u, "1.0")]
    [InlineData(0x40833333u, "4.1")]
    [InlineData(0x00000000u, "0.0")]
    [InlineData(0x80000000u, "-0.0")]
    [InlineData(0x3F800001u, "1.0000001")]
    [InlineData(0x41000001u, "8.000001")]
    [InlineData(0x4B800001u, "16777218.0")]
    [InlineData(0x3EAAAAACu, "0.33333337")]
    [InlineData(0x3DCCCCCEu, "0.10000001")]
    [InlineData(0x7FC00000u, "nan")]
    [InlineData(0xFFC00000u, "nan")]
    [InlineData(0x7F800000u, "inf")]
    [InlineData(0xFF800000u, "-inf")]
    public void Value_AFloat_IsTheShortestThatReadsBack(uint bits, string expected) =>
        Assert.Equal(expected, Typed(ValueKind.F32, TextFixture.Bytes(bits)));

    [Theory]
    [InlineData(0x4F000001u)]
    [InlineData(0x3089705Fu)]
    [InlineData(0x00000001u)]
    [InlineData(0x7F7FFFFFu)]
    [InlineData(0x43A5C1D7u)]
    public void Value_AFloat_ReadsBackAsTheSameBits(uint bits)
    {
        string text = Typed(ValueKind.F32, TextFixture.Bytes(bits));

        Assert.Equal(bits, BitConverter.SingleToUInt32Bits(float.Parse(text, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(ValueKind.Vector2, new uint[] { 0x41480000, 0x40400000 }, "(12.5, 3.0)")]
    [InlineData(ValueKind.Vector3, new uint[] { 0x41480000, 0x40400000, 0xC2210000 }, "(12.5, 3.0, -40.25)")]
    [InlineData(ValueKind.Rgb, new uint[] { 0x3F800000, 0, 0x40833333 }, "(1.0, 0.0, 4.1)")]
    [InlineData(ValueKind.Rgba, new uint[] { 0x3F800000, 0, 0x40833333, 0x3F000000 }, "(1.0, 0.0, 4.1, 0.5)")]
    [InlineData(ValueKind.F32, new uint[] { 0x3F800000, 0x40833333 }, "[1.0, 4.1]")]
    [InlineData(ValueKind.Vector2, new uint[] { 0, 0, 0x3F800000, 0x3F800000 }, "[(0.0, 0.0), (1.0, 1.0)]")]
    [InlineData(ValueKind.Vector3, new uint[] { 0x3F800000, 0x40833333 }, "0x3F800000 0x40833333")]
    public void Value_AWideField_PrintsEachValueOrWordsWhenTheyDontFit(ValueKind kind, uint[] words, string expected) =>
        Assert.Equal(expected, Typed(kind, TextFixture.Bytes(words)));

    [Theory]
    [InlineData(typeof(LiveBaseBits), new byte[] { 0, 0 }, "None")]
    [InlineData(typeof(LiveBaseBits), new byte[] { 0x01, 0 }, "Enabled")]
    [InlineData(typeof(LiveBaseBits), new byte[] { 0x83, 0x40 }, "Enabled | Persistent | 0x4080")]
    [InlineData(typeof(LiveBaseBits), new byte[] { 0x80, 0x40 }, "0x4080")]
    [InlineData(null, new byte[] { 0x01, 0 }, "0x0001")]
    [InlineData(null, new byte[] { 0x33 }, "0x33")]
    public void Value_Flags_NameTheirBits(Type? values, byte[] value, string expected) =>
        Assert.Equal(expected, Typed(ValueKind.Flags, value, values));

    [Fact]
    public void Value_AnEnum_IsItsMemberOrItsNumber()
    {
        string member = Enum.GetNames<PlatformType>()[0];
        byte value = Convert.ToByte(Enum.Parse<PlatformType>(member), CultureInfo.InvariantCulture);

        Assert.Equal(member, Typed(ValueKind.Enum, [value], typeof(PlatformType)));
        Assert.Equal("0xFE", Typed(ValueKind.Enum, [0xFE], typeof(PlatformType)));
        Assert.Equal("0xFE", Typed(ValueKind.Enum, [0xFE]));
    }

    [Theory]
    [InlineData(TextFixture.CrateId, true, "CRATE")]
    [InlineData(TextFixture.NamelessId, true, "0x00005678")]
    [InlineData(0x40833333u, true, "0x40833333 (no asset)")]
    [InlineData(TextFixture.CrateId, false, "0x00001234")]
    public void Value_AnAssetId_IsTheAssetsNameWhenTheDiscHasIt(uint id, bool hasDisc, string expected) =>
        Assert.Equal(expected, Print(Detail.Brief, TextFixture.Field(ValueKind.AssetId, 4), TextFixture.Bytes(id), hasDisc));

    [Fact]
    public void Value_ALookupSlotsId_IsHexadecimal() =>
        Assert.Equal("0x00001234", Print(Detail.Brief, TextFixture.Field(new LookupEntryName(5, false, TextFixture.CrateId, TextFixture.Crate)), TextFixture.Bytes(TextFixture.CrateId)));

    [Theory]
    [InlineData(Detail.Hex, ValueKind.F32, 0x40833333u, "0x40833333")]
    [InlineData(Detail.Hex, ValueKind.Address, 0u, "0x00000000")]
    [InlineData(Detail.Full, ValueKind.F32, 0x40833333u, "4.1 (0x40833333)")]
    [InlineData(Detail.Full, ValueKind.U32, 0x33u, "51 (0x00000033)")]
    [InlineData(Detail.Full, ValueKind.Address, 0u, "null")]
    [InlineData(Detail.Full, ValueKind.Bytes, 0x40833333u, "0x40833333")]
    [InlineData(Detail.Full, ValueKind.AssetId, 0x40833333u, "0x40833333 (no asset)")]
    [InlineData(Detail.Full, ValueKind.AssetId, TextFixture.CrateId, "CRATE (0x00001234)")]
    public void Value_ADetail_AddsOrTakesTheHexadecimal(Detail detail, ValueKind kind, uint value, string expected) =>
        Assert.Equal(expected, Print(detail, TextFixture.Field(kind, 4), TextFixture.Bytes(value)));

    [Theory]
    [InlineData(Detail.Brief, "unknown", "unknown")]
    [InlineData(Detail.Hex, "0x????4083", "0x????????")]
    [InlineData(Detail.Full, "unknown (0x????4083)", "unknown")]
    public void Value_APartialWriteOverUnknownBytes_ShowsWhichAreKnown(Detail detail, string value, string original)
    {
        FieldWrite write = new(new FootprintWord(0x58, 4, 0x40833333), 2, 0, 2);
        FieldClassification field = TextFixture.Classified(TextFixture.Field(ValueKind.F32, 4, writes: write), Target);
        ValueText text = new(TextFixture.Profile, TextFixture.Memory(), detail);

        Assert.Equal((value, original), (text.Value(field), text.Original(field)));
    }

    [Fact]
    public void Value_EveryFieldOfTheLayouts_Prints()
    {
        LiveField[] fields =
        [
            .. TextFixture.Profile.Live.Types.SelectMany(static type => type.Fields), .. TextFixture.Profile.Live.DirectoryRecord.Fields,
            .. TextFixture.Profile.Scene.Scene.Fields, .. TextFixture.Profile.Scene.WalkRecord.Fields,
            .. TextFixture.Profile.Scene.RecordArrays.SelectMany(static array => array.Record.Fields),
            .. TextFixture.Profile.Pools.InstanceFields, .. TextFixture.Profile.Pools.HeaderFields,
        ];

        Assert.All(fields, static field => Assert.NotEmpty(Typed(field.Kind, new byte[field.Size], field.Values)));
    }
}
