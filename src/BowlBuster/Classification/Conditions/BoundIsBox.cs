using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>bound.is-box</c>: whether the entity's bound is an oriented box, the only shape with a matrix.
/// </summary>
/// <remarks>
/// The bound update (<c>0x13AAF0</c>) reads the matrix only for type 4 (<c>0x13AB60</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class BoundIsBox(PlatformProfile profile) : LiveObjectPredicate(profile, "bound.is-box")
{
    private const uint OrientedBox = 4;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(live.After("bound.type") is OrientedBox);
}
