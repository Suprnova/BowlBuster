using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>menu.role</c>: what the object does in the pause menu's warp page.
/// </summary>
/// <remarks>
/// The menu's logic is all links between its objects, which every scene but the main menu loads, so the role is read from
/// them. A save writes the task counters from one Group it finds by name (<c>0x44690</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class RoleInMenu(PlatformProfile profile) : ObjectIdPredicate(profile, "menu.role")
{
    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(uint id, LandingMemory memory, int position) =>
        SceneObjects.Of(memory, position, Profile)?.Roles is not { } roles ? null
        : ConditionValue.Of(!roles.TryGetValue(id, out MenuRole role) ? "none" : role switch
        {
            MenuRole.IconGroupAll => "icon-group-all",
            MenuRole.PadCountersAll => "pad-counters-all",
            MenuRole.EvalGroup => "eval-group",
            MenuRole.WarpVisibleCond => "warp-visible-cond",
            MenuRole.IconGroup => "icon-group",
            MenuRole.TaskCounter => "task-counter",
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        });
}
