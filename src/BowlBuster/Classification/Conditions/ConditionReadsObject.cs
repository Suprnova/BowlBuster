using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>condition.reads-object</c>: whether what a Conditional checks is a value of the object its target names.
/// </summary>
/// <remarks>
/// The check (<c>0x31100</c>) reads which variable it is through live <c>+0x18</c>, an entry of the table at
/// <c>0x2B7340</c>, and looks the target up only for four of its entries (<c>0x31114</c>-<c>0x31126</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class ConditionReadsObject(PlatformProfile profile) : AssetPredicate(profile, "condition.reads-object")
{
    private const uint VariableOffset = 0x18;

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset) => SceneOf(field)?.WordOf(asset.Asset.Id, VariableOffset) is { } variable
        ? ConditionValue.Of(variable is 0x2B73F0 or 0x2B7400 or 0x2B7410 or 0x2B74A0)
        : null;
}
