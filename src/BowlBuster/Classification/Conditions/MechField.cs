using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>mech.field</c>: whether a mechanism reads the field of its motion asset, by the movement type and loop flags the
/// landing leaves it.
/// </summary>
/// <remarks>
/// The state machine (<c>0x16CA80</c>) reads both from the asset every frame. Types 0, 2, 3, 4 and 6 reach the slide
/// step (<c>0x15D320</c>), all but 0, 5 and 6 the rotate step (<c>0x15D600</c>), and 5 and 6 the scale step
/// (<c>0x15CF20</c>). It waits out the return delay only when loop flag 1 is set (<c>0x16CC14</c>), and the delay
/// after it only when flag 2 is clear (<c>0x16CC55</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class MechField(PlatformProfile profile) : AssetPredicate(profile, "mech.field")
{
    private const uint MotionOffset = 0x8C;
    private const string Movement = "Motion.Movement";
    private const string Loop = "Motion.Loop";
    private const uint ReturnToStart = 0x1;
    private const uint PlayOnce = 0x2;

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset)
    {
        if (asset.OffsetInAsset < MotionOffset) return ConditionValue.Of("not-a-mechanism");

        WrittenRecord motion = new(field, field.Field.Address - asset.OffsetInAsset + MotionOffset,
        [
            new LiveField(Movement, 0x4, 1, ValueKind.U8),
            new LiveField(Loop, 0x5, 1, ValueKind.Flags),
        ]);
        uint movement = motion.After(Movement);
        uint loop = motion.After(Loop);
        if (motion.Missing is { } reason) return ConditionValue.Missing(reason);

        bool isRead = (asset.OffsetInAsset - MotionOffset) switch
        {
            >= 0xC and < 0x1C => movement is 0 or 2 or 3 or 4 or 6,
            >= 0x1C and < 0x2C => movement is not (0 or 5 or 6),
            >= 0x2C and < 0x30 => (loop & ReturnToStart) is not 0,
            >= 0x30 and < 0x34 => (loop & PlayOnce) is 0,
            _ => movement is 5 or 6,
        };
        return ConditionValue.Of(isRead ? "read" : "unread");
    }
}
