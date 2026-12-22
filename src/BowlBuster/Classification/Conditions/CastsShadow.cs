using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>entity.casts-shadow</c>: whether the entity's flags have it draw its simple shadow, as the landing leaves them.
/// </summary>
/// <remarks>
/// The shadow render (<c>0x15B2B0</c>) hands <c>simpShadow</c> to <c>0x1AA380</c> for an entity with flag <c>0x8</c>
/// (<c>0x15B373</c>). It takes another path for flags <c>0x40</c> (<c>0x15B2DF</c>) and <c>0x10</c> (<c>0x15B358</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class CastsShadow(PlatformProfile profile) : LiveObjectPredicate(profile, "entity.casts-shadow")
{
    private const uint ShadowFlags = 0x58;
    private const uint SimpleShadow = 0x8;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of((live.After("flags") & ShadowFlags) is SimpleShadow);
}
