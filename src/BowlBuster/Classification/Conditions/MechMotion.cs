using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>mech.motion</c>: whether a mechanism ever runs the rotate step, by the type byte of its motion asset.
/// </summary>
/// <remarks>
/// The motion reset (<c>0x16BC60</c>) and the state machine (<c>0x16CA80</c>) slide types 0, 5 and 6 or scale them, and
/// bring every other type to the rotate step (<c>0x15D600</c>), alone or with a slide.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class MechMotion(PlatformProfile profile) : LiveObjectPredicate(profile, "mech.motion")
{
    private const uint TypeOffset = 4;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(live.ByteAt("motion.asset", TypeOffset) switch
    {
        0 => "slides",
        5 or 6 => "scales",
        _ => "rotates",
    });
}
