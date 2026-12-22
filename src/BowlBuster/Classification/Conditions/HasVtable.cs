using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>object.has-vtable</c>: whether the object had a vtable before the landing. The word is null in an object of a class
/// with no virtual methods, so nothing calls through it.
/// </summary>
/// <param name="profile">The platform.</param>
internal sealed class HasVtable(PlatformProfile profile) : LiveObjectPredicate(profile, "object.has-vtable")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(live.Before("vtable") is not 0);
}
