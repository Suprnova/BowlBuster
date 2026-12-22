using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>entity.has-driver</c>: whether another entity carries this one.
/// </summary>
/// <remarks>
/// The move step (<c>0x15A160</c>) reads the driver, and calls <c>transl</c>, only when the pointer isn't null (<c>0x15A1CA</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class HasDriver(PlatformProfile profile) : LiveObjectPredicate(profile, "entity.has-driver")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(live.After("driver") is not 0);
}
