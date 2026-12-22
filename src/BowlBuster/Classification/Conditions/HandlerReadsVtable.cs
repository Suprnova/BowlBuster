using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>handler.reads-vtable</c>: whether the object's event handler, as the landing leaves it, calls through its vtable.
/// </summary>
/// <remarks>
/// The handler of the menu and HUD elements (<c>0x12E710</c>, installed at <c>0x133704</c>) calls <c>[vtable + 0x20]</c> on
/// every event (<c>0x12E754</c>), unless the element's custom logic takes the event first (<c>0x12E741</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class HandlerReadsVtable(PlatformProfile profile) : LiveObjectPredicate(profile, "handler.reads-vtable")
{
    private const uint ElementHandler = 0x12E710;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(live.After("eventHandler") is ElementHandler);
}
