using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>model.has-skeleton</c>: whether the model was made with bones.
/// </summary>
/// <remarks>
/// An allocation stores the number of nodes in the model's skeleton (<c>0x18666A</c>), 0 when it has none.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class HasSkeleton(PlatformProfile profile) : ModelInstancePredicate(profile, "model.has-skeleton")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(WrittenRecord instance) => ConditionValue.Of(instance.Before("boneCount") is not 0);
}
