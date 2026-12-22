using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>reset.finds-by-name</c>: whether every reset looks the object up by its name.
/// </summary>
/// <remarks>
/// <c>0x67A50</c>, which the reset calls at <c>0x7045B</c>, builds each name with a format string (<c>0x298BEC</c>), hashes it and
/// probes the lookup table for the ID.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class FoundByName(PlatformProfile profile) : ObjectIdPredicate(profile, "reset.finds-by-name")
{
    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(uint id, LandingMemory memory, int position) => ConditionValue.Of(Profile.ResetNames.Ids.Contains(id));
}
