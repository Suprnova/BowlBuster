using BowlBuster.Platforms;
using System.Globalization;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>object.saved-bits</c>: how many bits of its scene's saved state the object took before the landing: 0 when it isn't
/// persistent or its type saves nothing, or <c>unknown</c> when its type's width isn't known.
/// </summary>
/// <remarks>
/// <c>zSceneSave</c> (<c>0x69730</c>) and <c>zSceneLoad</c> (<c>0x69BC6</c>) take the persistent objects in order, each with
/// the width of its type's handler.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class SavedBits(PlatformProfile profile) : LiveObjectPredicate(profile, "object.saved-bits")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of(
        !((LiveBaseBits)live.Before("baseFlags")).HasFlag(LiveBaseBits.Persistent) ? "0"
        : live.Type.SavedBits?.ToString(CultureInfo.InvariantCulture) ?? "unknown");
}
