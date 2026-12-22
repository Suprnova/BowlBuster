using BowlBuster.Catalog;
using BowlBuster.Platforms;

namespace BowlBuster.Tests.Catalog;

public class CatalogNamesTests
{
    private readonly CatalogNames names = new(PlatformProfile.XboxNtscU);

    private CatalogType Live(string type) => names.Regions["live"].Types[type];

    [Fact]
    public void Regions_Xbox_AreTheRegionsRulesClaimFieldsIn() =>
        Assert.Equal(
            ["asset", "asset-dir", "live", "model", "pointer-array", "pool", "record", "render", "scene", "walk"],
            names.Regions.Keys.Order(StringComparer.Ordinal));

    [Fact]
    public void Chain_LiveType_RunsThroughItsFamily() =>
        Assert.Equal(["Base", "Entity", "PLAT"], Live("PLAT").Chain);

    [Fact]
    public void Chain_LiveFamily_EndsWithTheFamily() =>
        Assert.Equal(["Base", "UI"], Live("UI").Chain);

    [Theory]
    [InlineData("Base", "destructible")]
    [InlineData("Base", "custom")]
    [InlineData("Entity", "visUpdate")]
    [InlineData("UI", "motion")]
    [InlineData("PLAT", "drv.driver")]
    public void Fields_LiveType_HoldsWhatItOrATypeInItLaysOut(string type, string field) =>
        Assert.Contains(field, Live(type).Fields);

    [Theory]
    [InlineData("Entity", "custom")]
    [InlineData("UI", "visUpdate")]
    [InlineData("CNTR", "destructible")]
    public void Fields_LiveType_LacksWhatNoTypeInItLaysOut(string type, string field) =>
        Assert.DoesNotContain(field, Live(type).Fields);

    [Theory]
    [InlineData("CounterAsset", new[] { "BaseAsset", "CounterAsset" })]
    [InlineData("SimpleObjectAsset", new[] { "BaseAsset", "EntityAsset", "SimpleObjectAsset" })]
    [InlineData("AnimationAsset", new[] { "AnimationAsset" })]
    public void Chain_AssetClass_RunsThroughTheClassesItDerivesFrom(string type, string[] chain) =>
        Assert.Equal(chain, names.Regions["asset"].Types[type].Chain);

    [Theory]
    [InlineData("BaseAsset", "Links[].CheckAssetId")]
    [InlineData("EntityAsset", "Position")]
    [InlineData("CounterAsset", "InitialValue")]
    public void Fields_AssetClass_HoldsItsFieldMapPaths(string type, string path) =>
        Assert.Contains(path, names.Regions["asset"].Types[type].Fields);

    [Fact]
    public void Fields_EveryLiveType_HaveTheLookupFields() =>
        Assert.All(names.Regions["live"].Types.Values, type =>
        {
            Assert.Contains(CatalogNames.LookupUnfindable, type.Fields);
            Assert.Contains(CatalogNames.LookupInvalid, type.Fields);
        });

    [Fact]
    public void Types_LayoutsWithoutAFamilysTypes_LeaveTheFamilyOut()
    {
        LiveLayouts live = new([new LiveType(0x16, "CNTR", 0x1C, [new LiveField("count", 0x18, 2, ValueKind.S16)])], [], [], new RecordLayout(0x60, []));

        CatalogNames onlyBase = new(PlatformProfile.XboxNtscU with { Live = live });

        Assert.Equal(["Base", "CNTR"], onlyBase.Regions["live"].Types.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("scene", "bases")]
    [InlineData("walk", "object")]
    [InlineData("model", "bucket")]
    [InlineData("asset-dir", "typeInfo")]
    public void Sole_RegionOfOneLayout_IsNamedAfterTheRegion(string region, string field)
    {
        CatalogType type = names.Regions[region].Sole!;

        Assert.Equal((region, true), (type.Name, type.Fields.Contains(field)));
    }

    [Fact]
    public void Sole_RegionOfSeveralLayouts_IsNull() =>
        Assert.Null(names.Regions["record"].Sole);

    [Theory]
    [InlineData("bases")]
    [InlineData(CatalogNames.AnyArray)]
    [InlineData(SceneStructures.GroupItems)]
    public void Fields_PointerArray_IsItsEntry(string array) =>
        Assert.Equal([CatalogNames.Entry], names.Regions["pointer-array"].Types[array].Fields);

    [Fact]
    public void Fields_Render_IsEmpty() =>
        Assert.Empty(names.Regions["render"].Sole!.Fields);

    [Theory]
    [InlineData("written", "4.1f", true)]
    [InlineData("written", "one", false)]
    [InlineData("write", "partial", true)]
    [InlineData("platform", "xbox", true)]
    [InlineData("platform", "ps2", false)]
    [InlineData("scene", "TR01", true)]
    [InlineData("scene", "tr01", false)]
    [InlineData("scene", "TR011", false)]
    [InlineData("object.events", "scene-begin", true)]
    [InlineData("ring.controlled", "true", true)]
    [InlineData("ring.controlled", "yes", false)]
    [InlineData("persistence.width", "0", true)]
    [InlineData("persistence.width", "35", true)]
    [InlineData("persistence.width", "unknown", true)]
    [InlineData("persistence.width", "-1", false)]
    [InlineData("persistence.width", "wide", false)]
    public void Accepts_ConditionValue_IsWhetherTheConditionCanTakeIt(string condition, string value, bool expected) =>
        Assert.Equal(expected, names.Conditions[condition].Accepts(value));

    [Theory]
    [InlineData("ring.controlled", new[] { "true", "false" })]
    [InlineData("mech.motion", new[] { "slides", "rotates", "scales" })]
    public void All_ListableCondition_IsEveryValue(string condition, string[] values) =>
        Assert.Equal(values, names.Conditions[condition].All);

    [Theory]
    [InlineData("scene")]
    [InlineData("persistence.width")]
    public void All_UnlistableCondition_IsNull(string condition) =>
        Assert.Null(names.Conditions[condition].All);

    [Fact]
    public void Predicates_All_HaveUniqueNames() =>
        Assert.Equal(Predicates.All.Count, Predicates.All.Select(static predicate => predicate.Name).Distinct(StringComparer.Ordinal).Count());
}
