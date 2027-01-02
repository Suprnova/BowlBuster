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
        new("render.bucket-add", new NamedValues(["returns", "in-view-faults", "culled-faults", "culled-writes", "unculled-faults", "unculled-writes", "unsettled", "above-heap", "no-original-bytes", "volatile"])),
        new("object.gets-exit-events", FlagValues.Instance),
        new("object.has-vtable", FlagValues.Instance),
        new("object.links", new NamedValues(["none", "unset", "overwritten", "intact"])),
        new("object.saved-bits", CountValues.Instance),
        new("object.events", new NamedValues(["scene-begin", "game-state-play", "pad", "other", "parameter", "none"])),
        new("handler.reads-vtable", FlagValues.Instance),
        new("reset.finds-by-name", FlagValues.Instance),
        new("ring.controlled", FlagValues.Instance),
        new("menu.role", new NamedValues(["icon-group-all", "pad-counters-all", "eval-group", "warp-visible-cond", "icon-group", "task-counter", "none"])),
        new("mech.motion", new NamedValues(["slides", "rotates", "scales"])),
        new("mech.field", new NamedValues(["read", "unread", "not-a-mechanism"])),
        new("drive.update", new NamedValues(["idle", "reads", "faults"])),
        new("entity.casts-shadow", FlagValues.Instance),
        new("entity.update", new NamedValues(["shared", "own", "none"])),
        new("entity.moves", FlagValues.Instance),
        new("entity.has-driver", FlagValues.Instance),
        new("entity.has-model", FlagValues.Instance),
        new("bound.is-box", FlagValues.Instance),
        new("field.was-set", FlagValues.Instance),
        new("walk.skips-object", FlagValues.Instance),
        new("model.is-free", FlagValues.Instance),
        new("model.visibility", new NamedValues(["drawn", "undrawn", "appears", "disappears"])),
        new("model.has-skeleton", FlagValues.Instance),
        new("flag.moving", new NamedValues(["gained", "lost", "same"])),
        new("flag.enabled", new NamedValues(["gained", "lost", "same"])),
        new("flag.persistent", new NamedValues(["gained", "lost", "same"])),
        new("persistence.width", CountValues.Instance),
        new("stream.downstream", new NamedValues(["task-boxes", "race-timers", "both", "other", "none"])),
        new("value-names-object", FlagValues.Instance),
        new("asset.is-saved", FlagValues.Instance),
        new("condition.reads-object", FlagValues.Instance),
        new("trigger.is-box", FlagValues.Instance),
        new("trigger.is-scanned", FlagValues.Instance),
        new("sound.is-attached", FlagValues.Instance),
        new("model.special-case", new NamedValues(["carried", "thrown", "boxed", "gathered", "none"])),
    ];
}
