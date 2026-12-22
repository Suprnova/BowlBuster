namespace BowlBuster.Catalog;

/// <summary>
/// A predicate an outcome's <c>when</c> can test: a value the classifier computes in code for the landing, by name.
/// </summary>
/// <param name="Name">The name the catalog tests it by.</param>
/// <param name="Values">The values it takes.</param>
public sealed record PredicateDeclaration(string Name, ConditionValues Values);

/// <summary>
/// The predicates the catalog can test.
/// </summary>
public static class Predicates
{
    /// <summary>
    /// Every predicate, with the values it takes.
    /// </summary>
    public static IReadOnlyList<PredicateDeclaration> All { get; } =
    [
        new("render.bucket-add", new NamedValues(["returns", "culled-faults", "culled-writes", "unculled-faults", "unculled-writes", "unsettled", "above-heap", "no-original-bytes", "volatile"])),
        new("object.gets-exit-events", FlagValues.Instance),
        new("object.updated-every-frame", FlagValues.Instance),
        new("object.has-vtable", FlagValues.Instance),
        new("object.links", new NamedValues(["none", "unset", "overwritten", "intact"])),
        new("object.saved-bits", CountValues.Instance),
        new("simp.update-list", new NamedValues(["listed", "unlisted", "unknown"])),
        new("object.events", new NamedValues(["pad", "scene-begin", "game-state-play", "other", "none"])),
        new("handler.reads-vtable", FlagValues.Instance),
        new("reset.finds-by-name", FlagValues.Instance),
        new("ring.controlled", FlagValues.Instance),
        new("object.is-player", FlagValues.Instance),
        new("menu.role", new NamedValues(["icon-group-all", "pad-counters-all", "eval-group", "warp-visible-cond", "icon-group", "none"])),
        new("mech.motion", new NamedValues(["slides", "rotates", "scales"])),
        new("drive.update", new NamedValues(["idle", "reads", "faults"])),
        new("entity.casts-shadow", FlagValues.Instance),
        new("flag.moving", new NamedValues(["gained", "lost", "same"])),
        new("flag.enabled", new NamedValues(["gained", "lost", "same"])),
        new("flag.persistent", new NamedValues(["gained", "lost", "same"])),
        new("persistence.width", CountValues.Instance),
        new("stream.downstream", new NamedValues(["task-boxes", "race-timers", "both", "other", "none"])),
        new("value-names-object", FlagValues.Instance),
    ];
}
