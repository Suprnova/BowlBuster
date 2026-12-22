using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>entity.has-model</c>: whether the landing leaves the entity a model pointer that isn't null.
/// </summary>
/// <remarks>
/// Without one, the shared entity update neither reads the entity's frame at its start (<c>0x159A6A</c>) nor runs its end
/// (<c>0x159B1A</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class HasModel(PlatformProfile profile) : LiveObjectPredicate(profile, "entity.has-model")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(live.After("model") is not 0);
}
