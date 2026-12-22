using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Classification;

public class ConditionTests
{
    private const uint Simulated = 0x900000;
    private const uint Recorded = 0x500000;
    private const uint Float = 0x40833333;
    private const string Xbox = "xbox";
    private const string Elsewhere = "elsewhere";

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly FootprintWord Zero = new(0x38, 4, 0);
    private static readonly FootprintWord FloatWord = new(0x58, 4, Float);
    private static readonly PlacedBlock Objects = Block(Simulated, 0x100);
    private static readonly FieldTarget Target = new UnknownRegionTarget(0);
    private static readonly PredicateDeclaration Truth = new("test.truth", FlagValues.Instance);
    private static readonly PredicateDeclaration Shade = new("test.shade", new NamedValues(["light", "dark"]));

    private static PlacedBlock Block(uint address, uint size, uint caller = 0x123456) =>
        new(0, 0, address - 0xC, address, size, new AllocRequest(size, 16, Recorded + (address - Simulated), caller));

    private static Landing LandingOn(PlacedBlock block, Dictionary<uint, byte> recorded) => new(
        new SphereAssignment(0, block.Address), null, new LandingHeap(0, 0, 0), [], [],
        new LandingMemory(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [block], [new LoadContext(new PresetCapture(recorded), [])]));

    private static LandingField Field(uint offset, uint size, params FieldWrite[] writes) =>
        new(Simulated + offset, size, new LandingRegion(RegionKind.Block, Objects, offset), null, writes);

    private static FieldContext Context(LandingField field, Dictionary<uint, byte>? recorded = null, PlacedBlock? block = null) =>
        new(LandingOn(block ?? Objects, recorded ?? []), field, Target, Xbox, "TEST");

    private static Dictionary<uint, byte> Recording(uint offset, params byte[] bytes) =>
        bytes.Select((value, index) => (Address: Recorded + offset + (uint)index, Value: value)).ToDictionary(static pair => pair.Address, static pair => pair.Value);

    private static PredicateSet Set(params IPredicate[] implementations) => new([Truth, Shade], implementations);

    [Fact]
    public void Written_OnlyTheZeroWord_IsZero() =>
        Assert.Equal(CatalogNames.WrittenZero, Context(Field(0, 4, new FieldWrite(Zero, 0, 0, 4))).Written);

    [Fact]
    public void Written_OnlyAFloatWord_IsTheFloat() =>
        Assert.Equal(CatalogNames.WrittenFloat, Context(Field(0, 2, new FieldWrite(FloatWord, 2, 0, 2))).Written);

    [Fact]
    public void Written_BothWords_IsBoth() =>
        Assert.Equal(CatalogNames.WrittenBoth, Context(Field(0, 8, new FieldWrite(Zero, 0, 0, 4), new FieldWrite(FloatWord, 0, 4, 4))).Written);

    [Theory]
    [InlineData(4u, CatalogNames.WriteWhole)]
    [InlineData(8u, CatalogNames.WritePartial)]
    public void Write_IsWholeExactlyWhenEveryByteIsWritten(uint size, string write) =>
        Assert.Equal(write, Context(Field(0, size, new FieldWrite(FloatWord, 0, 0, 4))).Write);

    [Fact]
    public void Value_AWholeWrite_IsTheWrittenBytesWithoutTheOriginal()
    {
        FieldContext context = Context(Field(0x10, 2, new FieldWrite(FloatWord, 2, 0, 2)));

        Assert.Equal([0x83, 0x40], context.Value.Bytes);
        Assert.Equal(Unavailable.NoOriginalBytes, context.Original.Reason);
    }

    [Fact]
    public void Value_APartialWrite_KeepsTheOriginalBytesItLeaves()
    {
        FieldContext context = Context(Field(0x10, 4, new FieldWrite(FloatWord, 0, 2, 2)), Recording(0x10, 1, 2, 3, 4));

        Assert.Equal([1, 2, 0x33, 0x33], context.Value.Bytes);
        Assert.Equal([1, 2, 3, 4], context.Original.Bytes);
    }

    [Fact]
    public void Value_APartialWriteWithNoOriginal_IsUnavailable() =>
        Assert.Equal(FieldBytes.Missing(Unavailable.NoOriginalBytes), Context(Field(0x10, 4, new FieldWrite(Zero, 0, 0, 2))).Value);

    [Fact]
    public void Original_InBytesRebuiltEveryFrame_IsVolatile()
    {
        PlacedBlock pool = Block(Simulated, 72_588, Platform.Sites.ModelPool);
        LandingField field = new(Simulated, 4, new LandingRegion(RegionKind.Block, pool, 0), null, [new FieldWrite(Zero, 0, 0, 2)]);

        FieldContext context = Context(field, Recording(0, 1, 2, 3, 4), pool);

        Assert.Equal(Unavailable.VolatileOriginal, context.Original.Reason);
        Assert.Equal(Unavailable.VolatileOriginal, context.Value.Reason);
    }

    [Fact]
    public void Evaluate_TheBuiltInConditions_AreTheLandings()
    {
        FieldContext context = Context(Field(0, 8, new FieldWrite(Zero, 0, 0, 4)));
        PredicateSet set = Set();

        string?[] values = [.. new[] { CatalogNames.Written, CatalogNames.Write, CatalogNames.Platform, CatalogNames.Scene }.Select(name => set.Evaluate(name, context).Value)];

        Assert.Equal([CatalogNames.WrittenZero, CatalogNames.WritePartial, Xbox, "TEST"], values);
    }

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void Evaluate_AnImplementedPredicate_IsItsValue(bool answer, string value)
    {
        PredicateSet set = Set(new Fixed(Truth.Name, Xbox, ConditionValue.Of(answer)));

        Assert.Equal(value, set.Evaluate(Truth.Name, Context(Field(0, 4))).Value);
    }

    [Theory]
    [InlineData(Unavailable.NoOriginalBytes)]
    [InlineData(Unavailable.VolatileOriginal)]
    public void Evaluate_APredicateThatCantBeComputed_IsUnavailableForItsReason(Unavailable reason)
    {
        PredicateSet set = Set(new Fixed(Shade.Name, Xbox, ConditionValue.Missing(reason)));

        Assert.Equal(ConditionValue.Missing(reason), set.Evaluate(Shade.Name, Context(Field(0, 4))));
    }

    [Fact]
    public void Evaluate_APredicateImplementedOnlyElsewhere_IsNoPredicate()
    {
        PredicateSet set = Set(new Fixed(Truth.Name, Elsewhere, ConditionValue.Of(true)));

        Assert.Equal(ConditionValue.Missing(Unavailable.NoPredicate), set.Evaluate(Truth.Name, Context(Field(0, 4))));
    }

    [Fact]
    public void Evaluate_AValueThePredicateIsntDeclaredWith_Throws()
    {
        PredicateSet set = Set(new Fixed(Shade.Name, Xbox, ConditionValue.Of("plaid")));

        Assert.Throws<InvalidOperationException>(() => set.Evaluate(Shade.Name, Context(Field(0, 4))));
    }

    [Fact]
    public void Evaluate_AConditionNothingDeclares_Throws() =>
        Assert.Throws<ArgumentException>(() => Set().Evaluate("test.nothing", Context(Field(0, 4))));

    [Theory]
    [InlineData(CatalogNames.Written)]
    [InlineData(CatalogNames.Write)]
    public void Evaluate_AFieldsConditionWithNoField_Throws(string condition)
    {
        ConditionContext landing = new(LandingOn(Objects, []), Xbox, "TEST");

        Assert.Throws<ArgumentException>(() => Set().Evaluate(condition, landing));
    }

    [Fact]
    public void PredicateSet_AnUndeclaredImplementation_Throws() =>
        Assert.Throws<ArgumentException>(() => Set(new Fixed("test.nothing", Xbox, ConditionValue.Of(true))));

    [Fact]
    public void PredicateSet_TwoImplementationsOnOnePlatform_Throws() =>
        Assert.Throws<ArgumentException>(() => Set(new Fixed(Truth.Name, Xbox, ConditionValue.Of(true)), new Fixed(Truth.Name, Xbox, ConditionValue.Of(false))));

    [Fact]
    public void Library_OnAPlatformWithNoImplementations_IsNoPredicate() =>
        Assert.All(Predicates.All, predicate => Assert.Equal(Unavailable.NoPredicate, PredicateSet.Library.Evaluate(predicate.Name, Context(Field(0, 4)) with { Platform = Elsewhere }).Reason));

    [Fact]
    public void IsAnyOf_AnUnavailableValue_IsUndecided() =>
        Assert.Null(ConditionValue.Missing(Unavailable.NoPredicate).IsAnyOf(["true"]));

    [Theory]
    [InlineData("dark", true)]
    [InlineData("light", false)]
    public void IsAnyOf_AKnownValue_IsWhetherItIsListed(string value, bool listed) =>
        Assert.Equal(listed, ConditionValue.Of(value).IsAnyOf(["dark"]));

    [Fact]
    public void ReasonName_EveryReason_IsAReasonTheClassifierGives() =>
        Assert.All(Enum.GetValues<Unavailable>(), static reason => Assert.Contains(reason.ReasonName(), RuleCatalog.ClassifierReasons));

    private sealed class Fixed(string name, string platform, ConditionValue value) : IPredicate
    {
        public string Name => name;

        public string Platform => platform;

        public ConditionValue Evaluate(ConditionContext context) => value;
    }
}
