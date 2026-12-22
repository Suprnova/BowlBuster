using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;

namespace BowlBuster.Tests.Classification;

public class PlaceTextTests
{
    private static readonly PlaceText Places = new(TextFixture.Profile);
    private static readonly LayerId Layer = new(@"B1\test", 2);
    private static readonly AssetRef Barrel = new(0x77, "BARREL", typeof(object));

    public static TheoryData<RegionName, string> Names
    {
        get
        {
            ModelPoolShape pool = TextFixture.Profile.Pools.Shapes[2];
            LiveObjectName crate = new(TextFixture.Plat, 3, TextFixture.CrateId, TextFixture.Crate, 0, null);
            return new()
            {
                { crate, "CRATE (PLAT)" },
                { crate with { Asset = null }, "PLAT #3 (id 0x00001234)" },
                { crate with { Asset = null, Id = null }, "PLAT #3" },
                { new LayerAssetName(Layer, TextFixture.Crate, 0, null), "CRATE (Object)" },
                { new LayerPaddingName(Layer, TextFixture.Crate, Barrel, 0), "padding between CRATE and BARREL, B1/test layer 2" },
                { new LayerSlackName(Layer, Barrel, 0), "padding after BARREL, B1/test layer 2" },
                { new AssetDirectoryName(@"B1\test", 9, TextFixture.Crate, 0, null), "CRATE's record in B1/test's asset directory" },
                { new LookupEntryName(2625, true, null, null), "lookup slot 2625" },
                { new PointerEntryName("trigs", 7, null), "entry 7 of trigs" },
                { new PointerEntryName("items", 1, null, crate), "entry 1 of CRATE's items" },
                { new SceneName(0, null), "the scene" },
                { new EnvName(0), "the scene's environment" },
                { new WalkRecordName(1, 8, 0, null), "walk record 8 of category 1" },
                { new WalkRecordName(1, null, 0, null), "the list of walk category 1" },
                { new ModelMatrixName(pool, 5, 3, 0), "model pool 2's instance 5, bone matrix 3" },
                { new ModelMatrixName(null, 0, 3, 0), "a model instance, bone matrix 3" },
                { new ModelPoolHeaderName(pool, 0, null), "model pool 2's header" },
                { new ModelInstanceName(pool, 5, 0, null), "model pool 2's instance 5" },
                { new ModelInstanceName(null, 0, 0, null), "a model instance" },
                { new ParticlePoolName(4, 0), "particle pool chunk 4" },
                { new RecordArrayName("surfaces", 6, 0, null), "surfaces record 6" },
                { new UnknownRegionName(0x1381FD), "a block allocated from 0x1381FD" },
            };
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Of_ARegion_NamesWhatItHolds(RegionName name, string expected) => Assert.Equal(expected, Places.Of(name));

    [Theory]
    [InlineData(RegionKind.Header, "the header of a block allocated from 0x")]
    [InlineData(RegionKind.Padding, "padding between two blocks")]
    [InlineData(RegionKind.Freed, "memory this load freed")]
    [InlineData(RegionKind.AboveHeap, "above this load's heap")]
    [InlineData(RegionKind.Block, "a block allocated from 0x")]
    public void Of_AFieldWithNoName_IsTheMemorysKind(RegionKind kind, string expected) =>
        Assert.StartsWith(expected, Places.Of(TextFixture.Classified(TextFixture.Field(null, kind: kind), new VerdictTarget(EngineVerdict.Padding))), StringComparison.Ordinal);

    [Fact]
    public void Of_AnObjectsField_HasTheMostSpecificType() =>
        Assert.Equal("LIFT (PLAT/Mechanism)", Places.Of(TextFixture.OnLift("id")));

    [Theory]
    [InlineData("LIFT", "LIFT")]
    [InlineData("", "PLAT/Mechanism #3")]
    [InlineData(null, "PLAT/Mechanism #3")]
    public void Object_InASentence_IsItsNameOrItsTypeAndElement(string? name, string expected)
    {
        FieldClassification field = TextFixture.OnLift("id") with { Target = new RuleTarget(TextFixture.Lift with { ObjectName = name }, "id") };

        Assert.Equal(expected, PlaceText.Object(FieldIdentity.Of(field)));
    }
}
