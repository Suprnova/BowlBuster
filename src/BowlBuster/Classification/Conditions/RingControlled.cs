using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>ring.controlled</c>: whether the scene's ring controller lists the object.
/// </summary>
/// <remarks>
/// The controller looks every ring of its asset's list up again at each reset (<c>0x687A0</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class RingControlled(PlatformProfile profile) : ObjectIdPredicate(profile, "ring.controlled")
{
    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(uint id, LandingMemory memory, int position) =>
        SceneObjects.Of(memory, position, Profile)?.Rings is { } rings ? ConditionValue.Of(rings.Contains(id)) : null;
}
