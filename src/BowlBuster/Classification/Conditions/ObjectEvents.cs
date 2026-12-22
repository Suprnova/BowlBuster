using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>object.events</c>: the surest thing to send the object an event by its ID.
/// </summary>
/// <remarks>
/// A link finds its target in the lookup table as it fires (<c>0x15E222</c>-<c>0x15E285</c>), and so does a script's event
/// (<c>0x5D300</c>). A reset's broadcast (<c>0x7B2E0</c>) reaches the links of every enabled object but Groups, and has no
/// activating object, so a link that checks for one doesn't fire. A Group passes events on by pointer, which isn't counted.
/// Links and scripts also look up an object to pass along with the event (<c>0x15E259</c>, <c>0x5D36D</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class ObjectEvents(PlatformProfile profile) : ObjectIdPredicate(profile, "object.events")
{
    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(uint id, LandingMemory memory, int position) =>
        SceneObjects.Of(memory, position, Profile)?.Events is not { } events ? null
        : !events.TryGetValue(id, out SceneObjects.EventSource source) ? ConditionValue.Of("none")
        : ConditionValue.Of(source switch
        {
            SceneObjects.EventSource.Pad => "pad",
            SceneObjects.EventSource.SceneBegin => "scene-begin",
            SceneObjects.EventSource.GameStatePlay => "game-state-play",
            SceneObjects.EventSource.Parameter => "parameter",
            _ => "other",
        });
}
