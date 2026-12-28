using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>trigger.is-scanned</c>: whether the game looks through the trigger's links for camera events every frame, as the
/// landing leaves it.
/// </summary>
/// <remarks>
/// The scan (<c>0x2B4F0</c>) skips a disabled trigger (<c>0x2B552</c>), and one whose asset has the direction gate, bit 0
/// of the flags at <c>+0x8C</c> (<c>0x2B55F</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class TriggerIsScanned(PlatformProfile profile) : LiveObjectPredicate(profile, "trigger.is-scanned")
{
    private const uint FlagsOffset = 0x8C;
    private const byte DirectionGate = 0x1;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(
        ((LiveBaseBits)live.After("baseFlags")).HasFlag(LiveBaseBits.Enabled) && (live.ByteAt("asset", FlagsOffset) & DirectionGate) is 0);
}
