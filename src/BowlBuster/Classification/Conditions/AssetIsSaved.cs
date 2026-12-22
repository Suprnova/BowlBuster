using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>asset.is-saved</c>: whether the asset's flags have Persistent as the landing leaves them, so a reset ends with its
/// object's saved state in place of what the asset gives.
/// </summary>
/// <remarks>
/// The scene reset (<c>0x701E0</c>) resets every object from its asset, then loads the saved state (<c>0x703DE</c>) of
/// those with Persistent (<c>0x69BC0</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class AssetIsSaved(PlatformProfile profile) : AssetPredicate(profile, "asset.is-saved")
{
    private const string Flags = "Physical.BaseFlags";

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset)
    {
        WrittenRecord header = new(field, field.Field.Address - asset.OffsetInAsset, [new LiveField(Flags, 0x6, 2, ValueKind.Flags)]);
        bool isPersistent = ((LiveBaseBits)header.After(Flags)).HasFlag(LiveBaseBits.Persistent);

        return header.Missing is { } reason ? ConditionValue.Missing(reason) : ConditionValue.Of(isPersistent);
    }
}
