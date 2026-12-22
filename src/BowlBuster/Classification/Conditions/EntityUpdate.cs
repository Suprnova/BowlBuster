using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>entity.update</c>: what the scene runs on the entity every frame: the update that entities share, only its type's
/// own, or nothing.
/// </summary>
/// <remarks>
/// The scene update calls <c>[object + 0x38]</c> of each enabled object in its update array (<c>0x708D2</c>-<c>0x70A94</c>)
/// and of each SIMP in the update list (<c>0x8D560</c>), but for those with base flag <c>0x40</c>. A platform's update
/// (<c>0x6DEF0</c>) and a SIMP's (<c>0x8D840</c>) call the shared one, <c>0x17AF60</c>. The player and pickups are in neither
/// list: the game loop calls the player's update, and <c>0xB0FC0</c> the pickups' without reading the pointer.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class EntityUpdate(PlatformProfile profile) : LiveObjectPredicate(profile, "entity.update")
{
    private const uint Suppressed = 0x40;
    private const uint SharedUpdate = 0x17AF60;
    private const uint PlatformUpdate = 0x6DEF0;
    private const uint SimpUpdate = 0x8D840;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live)
    {
        uint flags = live.After("baseFlags");
        bool isRun = (flags & Suppressed) is 0 && (live.Type.Name is "SIMP" || (flags & (uint)LiveBaseBits.Enabled) is not 0);

        return ConditionValue.Of(
            !isRun || !live.IsUpdated(Profile) ? "none"
            : live.Before("update") is SharedUpdate or PlatformUpdate or SimpUpdate ? "shared"
            : "own");
    }
}
