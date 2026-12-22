using BowlBuster.Catalog;
using BowlBuster.Platforms;
using EvilHop.Assets;

namespace BowlBuster.Tests.Catalog;

public class SubtypeTests
{
    private const string Platforms = """
        live:
          PLAT: { by: platform.type, values: PlatformType }
        """;

    private readonly CatalogNames names = new(PlatformProfile.XboxNtscU);

    private CatalogNames Read(string yaml) => names.WithSubtypes(new StringReader(yaml));

    private CatalogException ReadFailing(string yaml) => Assert.Throws<CatalogException>(() => Read(yaml));

    private static CatalogType Find(CatalogNames names, string type) =>
        names.TryFindType("live", type, out CatalogType? found, out string? problem) ? found : throw new InvalidOperationException(problem);

    private static string Problem(CatalogNames names, string type)
    {
        Assert.False(names.TryFindType("live", type, out _, out string? problem));
        return problem;
    }

    [Fact]
    public void WithSubtypes_Discriminator_IsRead()
    {
        CatalogNames withSubtypes = Read(Platforms);

        Assert.Equal(new Discriminator("live", "PLAT", "platform.type", typeof(PlatformType)), Assert.Single(withSubtypes.Discriminators));
    }

    [Theory]
    [InlineData("")]
    [InlineData("live:")]
    public void WithSubtypes_NoDiscriminators_ReadsNone(string yaml) =>
        Assert.Empty(Read(yaml).Discriminators);

    [Fact]
    public void TryFindType_NamedSubtype_ContinuesItsTypesChainWithItsFields()
    {
        CatalogNames withSubtypes = Read(Platforms);

        CatalogType mechanism = Find(withSubtypes, "PLAT/Mechanism");

        Assert.Equal(["Base", "Entity", "PLAT", "PLAT/Mechanism"], mechanism.Chain);
        Assert.Same(Find(withSubtypes, "PLAT").Fields, mechanism.Fields);
    }

    [Theory]
    [InlineData("PLAT/0x0E")]
    [InlineData("PLAT/0xFE")]
    public void TryFindType_SubtypeByANumberNoMemberHas_IsFound(string type) =>
        Assert.Equal(type, Find(Read(Platforms), type).Name);

    [Theory]
    [InlineData("PLAT/0x04", "as Mechanism")]
    [InlineData("PLAT/0x4", "as 0x04")]
    [InlineData("PLAT/0x004", "as 0x04")]
    [InlineData("PLAT/0x0e", "neither a PlatformType")]
    [InlineData("PLAT/mechanism", "neither a PlatformType")]
    [InlineData("PLAT/11", "neither a PlatformType")]
    public void TryFindType_SubtypeWrittenWrongly_SaysHow(string type, string problem) =>
        Assert.Contains(problem, Problem(Read(Platforms), type), StringComparison.Ordinal);

    [Fact]
    public void TryFindType_SubtypeOfATypeWithoutDiscriminator_SaysSo() =>
        Assert.Contains("no discriminator", Problem(Read(Platforms), "SIMP/0x01"), StringComparison.Ordinal);

    [Fact]
    public void TryFindType_SubtypeByNameWithoutAnEnum_SaysOnlyNumbersName()
    {
        CatalogNames withSubtypes = Read("live:\n  PLAT: { by: platform.type }");

        Assert.Equal("PLAT/0x04", Find(withSubtypes, "PLAT/0x04").Name);
        Assert.Contains("no enum", Problem(withSubtypes, "PLAT/Mechanism"), StringComparison.Ordinal);
    }

    [Fact]
    public void TryFindType_SecondDiscriminator_SplitsTheSubtype()
    {
        CatalogNames withSubtypes = Read(Platforms + "\n  PLAT/Mechanism: { by: motion.kind }");

        Assert.Equal(["Base", "Entity", "PLAT", "PLAT/Mechanism", "PLAT/Mechanism/0x04"], Find(withSubtypes, "PLAT/Mechanism/0x04").Chain);
    }

    [Theory]
    [InlineData("live:\n  PLAT/Mechanism: { by: motion.kind }\n  PLAT: { by: platform.type, values: PlatformType }")]
    public void WithSubtypes_SubtypeWrittenBeforeItsType_IsRead(string yaml) =>
        Assert.Equal(2, Read(yaml).Discriminators.Count);

    [Theory]
    [InlineData("asset:\n  PickupAsset: { by: Kind }", "no field 'Kind'")]
    [InlineData("assets:\n  PickupAsset: { by: Flags }", "no region 'assets'")]
    [InlineData("live:\n  PLATFORM: { by: platform.type }", "no type 'PLATFORM'")]
    [InlineData("live:\n  PLAT: { by: platform.kind }", "no field 'platform.kind'")]
    [InlineData("live:\n  PLAT: { values: PlatformType }", "'by' names no field")]
    [InlineData("live:\n  PLAT: { by: platform.type, values: PlatformTypes }", "no enum named 'PlatformTypes'")]
    [InlineData("live:\n  SIMP/0x01: { by: sflags }", "no discriminator")]
    public void WithSubtypes_BreakingARule_Throws(string yaml, string problem) =>
        Assert.Contains(problem, Assert.Single(ReadFailing(yaml).Problems), StringComparison.Ordinal);

    [Theory]
    [InlineData("live:\n  PLAT: { by: platform.type }\n  PLAT: { by: motion.kind }\n")]
    [InlineData("live:\n  PLAT: { by: platform.type, value: PlatformType }\n")]
    public void WithSubtypes_KeyWrittenTwiceOrUnknown_ThrowsWithTheLine(string yaml) =>
        Assert.StartsWith("Line ", Assert.Single(ReadFailing(yaml).Problems), StringComparison.Ordinal);

    [Fact]
    public void WithSubtypes_TwoProblems_ListsBoth() =>
        Assert.Equal(2, ReadFailing("live:\n  PLAT: { by: nope }\n  SIMP: { by: nope }").Problems.Count);

    [Fact]
    public void Load_RepositoryTypes_SplitPlatformsByType()
    {
        using StreamReader reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "catalog", "types.yaml"));

        CatalogNames withSubtypes = names.WithSubtypes(reader);

        Assert.Equal("PLAT/Mechanism", Find(withSubtypes, "PLAT/Mechanism").Name);
    }
}
