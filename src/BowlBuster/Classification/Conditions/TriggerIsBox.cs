using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>trigger.is-box</c>: whether the trigger was built as a box, the one shape a reset places by the asset's corners.
/// </summary>
/// <remarks>
/// The trigger reset tests the shape at live <c>+0x1C</c>, and leaves out the corners when it isn't 0 (<c>0x8EB30</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class TriggerIsBox(PlatformProfile profile) : AssetPredicate(profile, "trigger.is-box")
{
    private const uint ShapeOffset = 0x1C;

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset) => SceneOf(field)?.WordOf(asset.Asset.Id, ShapeOffset) is { } word
        ? ConditionValue.Of((byte)word is 0)
        : null;
}
