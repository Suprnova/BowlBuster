using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>object.links</c>: what the event dispatch finds when it walks the object's links, as the landing leaves them.
/// </summary>
/// <remarks>
/// The dispatch never reads the link pointer of an object whose link count is 0 (<c>0x15E20A</c>). Otherwise it reads the
/// first link through it with no null check (<c>0x15E222</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class Links(PlatformProfile profile) : LiveObjectPredicate(profile, "object.links")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(
        live.After("linkCount") is 0 ? "none"
        : live.After("links") is 0 ? "unset"
        : live.Writes("links") ? "overwritten"
        : "intact");
}
