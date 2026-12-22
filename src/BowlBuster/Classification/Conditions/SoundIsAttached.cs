using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>sound.is-attached</c>: whether the sound effect's flags, as the landing leaves them, make it play from the object
/// it names.
/// </summary>
/// <remarks>
/// Starting the sound looks the object up only when bit <c>0x4</c> of the asset's flags is set (<c>0x1AACB8</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class SoundIsAttached(PlatformProfile profile) : AssetPredicate(profile, "sound.is-attached")
{
    private const string Flags = "Physical.SoundFlags";
    private const uint PlayFromEntity = 0x4;

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset)
    {
        WrittenRecord sound = new(field, field.Field.Address - asset.OffsetInAsset, [new LiveField(Flags, 0x1C, 4, ValueKind.Flags)]);
        bool isAttached = (sound.After(Flags) & PlayFromEntity) is not 0;

        return sound.Missing is { } reason ? ConditionValue.Missing(reason) : ConditionValue.Of(isAttached);
    }
}
