using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>object.gets-exit-events</c>: whether the events sent to every object when a scene is left or reset reach the
/// object's handler and links, as the landing leaves it.
/// </summary>
/// <remarks>
/// The broadcast (<c>0x7B2E0</c>) skips Groups (<c>0x7B30E</c>), and the dispatch (<c>0x15E180</c>) then skips the handler
/// (<c>0x15E1A4</c>) and the links (<c>0x15E200</c>) of a disabled object.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class GetsExitEvents(PlatformProfile profile) : LiveObjectPredicate(profile, "object.gets-exit-events")
{
    private const uint Group = 0x11;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) =>
        ConditionValue.Of(((LiveBaseBits)live.After("baseFlags")).HasFlag(LiveBaseBits.Enabled) && live.After("baseType") is not Group);
}
