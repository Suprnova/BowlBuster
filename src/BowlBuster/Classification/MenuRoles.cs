namespace BowlBuster.Classification;

/// <summary>
/// What an object does in the pause menu's warp page.
/// </summary>
internal enum MenuRole
{
    /// <summary>The Group every focused world hides, which clears the slots that can be selected.</summary>
    IconGroupAll,

    /// <summary>The Group of the counters that say which slots can be selected.</summary>
    PadCountersAll,

    /// <summary>A world's Group of the Conditionals that read its tasks' states.</summary>
    EvalGroup,

    /// <summary>A slot's Conditional that turns the warp on or off as the slot is focused.</summary>
    WarpVisibleCond,

    /// <summary>A slot's icon for a locked task, which turns the slot's warp off as it shows.</summary>
    IconGroup,

    /// <summary>A task's state, which the save carries from scene to scene.</summary>
    TaskCounter,
}

/// <summary>
/// A link of a scene's object.
/// </summary>
/// <param name="From">The sender's ID.</param>
/// <param name="Event">The event the sender gets for the link to fire.</param>
/// <param name="Sends">The event it sends.</param>
/// <param name="To">The target's ID.</param>
internal readonly record struct SceneLink(uint From, uint Event, uint Sends, uint To);

/// <summary>
/// Reads each object's role in the warp page from the links between the scene's objects.
/// </summary>
/// <param name="kinds">What each object is, by ID.</param>
/// <param name="links">Every link of the scene's objects.</param>
/// <param name="groups">The IDs of each Group's items, by the Group's ID.</param>
internal sealed class MenuRoles(IReadOnlyDictionary<uint, MenuRoles.Kind> kinds, IEnumerable<SceneLink> links, IReadOnlyDictionary<uint, IReadOnlyList<uint>> groups)
{
    private const uint Visible = 3;
    private const uint Invisible = 4;
    private const uint Evaluate = 60;
    private const uint IsTrue = 61;
    private const uint IsFalse = 62;
    private const uint Focus = 94;
    private const uint Count1 = 402;
    private const uint EvaluateCounter = 671;
    private const uint Count0 = 672;

    private readonly ILookup<uint, SceneLink> into = links.ToLookup(static link => link.To);
    private readonly ILookup<uint, SceneLink> outOf = links.ToLookup(static link => link.From);

    /// <summary>
    /// What the roles tell objects apart by.
    /// </summary>
    public enum Kind
    {
        /// <summary>Anything the roles don't name.</summary>
        Other,

        /// <summary>A Group.</summary>
        Group,

        /// <summary>A Conditional.</summary>
        Conditional,

        /// <summary>A Counter.</summary>
        Counter,

        /// <summary>A menu or HUD element.</summary>
        Element,
    }

    /// <summary>
    /// The role of every object that has one, by ID.
    /// </summary>
    public IReadOnlyDictionary<uint, MenuRole> Read() => kinds.Keys
        .Select(id => (Id: id, Role: RoleOf(id)))
        .Concat(TaskCounters().Select(static id => (Id: id, Role: (MenuRole?)MenuRole.TaskCounter)))
        .Where(static found => found.Role is not null)
        .ToDictionary(static found => found.Id, static found => found.Role!.Value);

    private MenuRole? RoleOf(uint id)
    {
        SceneLink[] gets = [.. into[id]];
        SceneLink[] sends = [.. outOf[id]];

        return (kinds[id], gets, sends) switch
        {
            (Kind.Group, [_, ..], [{ Event: Invisible, Sends: Count0 } clears]) when KindOf(clears.To) is Kind.Group && gets.All(link => IsFocus(link, Invisible)) => MenuRole.IconGroupAll,
            (Kind.Group, [{ Event: Invisible, Sends: Count0 } cleared], []) when KindOf(cleared.From) is Kind.Group => MenuRole.PadCountersAll,
            (Kind.Group, [var evaluated], []) when IsFocus(evaluated, EvaluateCounter) => MenuRole.EvalGroup,
            (Kind.Group, _, _) when Sets(sends, Visible, Count1) && Sets(sends, Visible, Count0) => MenuRole.IconGroup,
            (Kind.Conditional, [var focused], [_, _]) when IsFocus(focused, Evaluate) && Sets(sends, IsTrue, Count1) && Sets(sends, IsFalse, Count0) => MenuRole.WarpVisibleCond,
            _ => null,
        };
    }

    /// <summary>
    /// The save finds the task counters' Group by name, so no link names it, and it holds nothing but Counters.
    /// </summary>
    private IEnumerable<uint> TaskCounters() => groups
        .Where(group => !into.Contains(group.Key) && group.Value.All(item => KindOf(item) is Kind.Counter))
        .SelectMany(static group => group.Value)
        .Distinct();

    private bool Sets(SceneLink[] sends, uint on, uint count) => sends.Any(link => link.Event == on && link.Sends == count && KindOf(link.To) is Kind.Counter);

    private bool IsFocus(SceneLink link, uint sends) => link.Event is Focus && link.Sends == sends && KindOf(link.From) is Kind.Element;

    private Kind KindOf(uint id) => kinds.GetValueOrDefault(id);
}
