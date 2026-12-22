using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>entity.moves</c>: whether the shared entity update runs the entity's move step.
/// </summary>
/// <remarks>
/// The update (<c>0x17AF60</c>) calls the move step (<c>0x15A160</c>) only for bit 0 of <c>pflags</c> (<c>0x17AF8C</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class EntityMoves(PlatformProfile profile) : LiveObjectPredicate(profile, "entity.moves")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of((live.After("pflags") & 1) is not 0);
}
