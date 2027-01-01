namespace BowlBuster.Catalog;

/// <summary>
/// A catalog rule: what a landing does to the fields it claims on a type, as a list of outcomes tried in order.
/// </summary>
/// <param name="Id">The rule's ID, which results, evidence and hypotheses cite.</param>
/// <param name="Region">The region of the blocks the rule is for.</param>
/// <param name="Type">The type, or subtype, whose fields the rule claims.</param>
/// <param name="Fields">The fields the rule claims; none for a rule classified once per landing, as the render path's.</param>
/// <param name="Outcomes">The outcomes, in the order they are tried. The first whose conditions all match applies.</param>
public sealed record Rule(string Id, string Region, CatalogType Type, IReadOnlyList<string> Fields, IReadOnlyList<Outcome> Outcomes)
{
    /// <summary>
    /// The exact asset name of the one object the rule is for, or <see langword="null"/> for every object of its type.
    /// </summary>
    public string? ObjectName { get; init; }

    /// <summary>
    /// The condition whose every value the outcomes map, or <see langword="null"/> when the rule covers none.
    /// </summary>
    public string? Covers { get; init; }

    /// <summary>
    /// The predicates every result of the rule records, whatever the outcome, and which its texts may show as
    /// placeholders, in the order the rule lists them.
    /// </summary>
    public IReadOnlyList<string> Shows { get; init; } = [];

    /// <summary>
    /// Whether a landing no outcome matches is handed to the next rule that claims the field, as <c>otherwise: inherit</c>.
    /// </summary>
    public bool Inherits { get; init; }

    /// <summary>
    /// Technical notes on the rule as a whole. Read by people only.
    /// </summary>
    public string? Notes { get; init; }

    /// <summary>
    /// Reads the rules of one rule file and checks each against the names and vocabulary it may use.
    /// </summary>
    /// <param name="reader">The YAML to read.</param>
    /// <param name="names">The regions, types, fields and conditions the rules may name.</param>
    /// <param name="vocabulary">The effect kinds and unknown reasons the outcomes may name.</param>
    /// <param name="source">What the YAML comes from, named by the exception when it has problems.</param>
    /// <returns>The rules, in file order.</returns>
    /// <exception cref="CatalogException">The YAML is invalid or a rule breaks the catalog's rules.</exception>
    public static IReadOnlyList<Rule> ReadFile(TextReader reader, CatalogNames names, Vocabulary vocabulary, string source)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(vocabulary);
        return RuleReader.Read(reader, names, vocabulary, source);
    }
}

/// <summary>
/// One case of a rule: the conditions that select it and what the landing then does, on three independent axes: the
/// effects, a validated crash, and an unknown.
/// </summary>
/// <param name="Id">The outcome's ID within its rule.</param>
public sealed record Outcome(string Id)
{
    /// <summary>
    /// The conditions, each a name and the values that match it; every one must match. Empty for an outcome that always
    /// applies once it is reached.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> When { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>
    /// What the landing does.
    /// </summary>
    public IReadOnlyList<Effect> Effects { get; init; } = [];

    /// <summary>
    /// When the landing crashes the game, or <see langword="null"/> when the outcome claims no crash. Rated only by a
    /// harness run that shows it, or reported as a suspect while its trace alone backs it.
    /// </summary>
    public CrashWindow? Crash { get; init; }

    /// <summary>
    /// The reason what the landing does isn't known, or <see langword="null"/> when nothing is unknown.
    /// </summary>
    public string? Unknown { get; init; }

    /// <summary>
    /// When a suspected crash would happen, for an outcome whose <see cref="Unknown"/> is <c>suspected-crash</c>.
    /// </summary>
    public CrashWindow? Suspect { get; init; }

    /// <summary>
    /// What backs the outcome's claim, or <see langword="null"/> for an outcome that claims no effect and no crash.
    /// </summary>
    public OutcomeStatus? Status { get; init; }

    /// <summary>
    /// Whether the outcome's evidence cites every step from the written value to its result, with nothing assumed.
    /// </summary>
    public bool Traced { get; init; }

    /// <summary>
    /// The harness runs, recordings and readings of the executable that back the outcome.
    /// </summary>
    public IReadOnlyList<Evidence> Evidence { get; init; } = [];

    /// <summary>
    /// A one-line summary in plain English, with placeholders such as <c>{object}</c> filled from the landing.
    /// </summary>
    public string? Report { get; init; }

    /// <summary>
    /// A few sentences in plain English for a runner, on what happens and why it matters, with the same placeholders.
    /// Never holds an address.
    /// </summary>
    public string? Explanation { get; init; }

    /// <summary>
    /// Technical notes: mechanism, trace steps, caveats, credit and runners' terms.
    /// </summary>
    public string? Notes { get; init; }
}

/// <summary>
/// An effect a landing has, and when it takes effect.
/// </summary>
/// <param name="Kind">The effect's kind, as the vocabulary declares it.</param>
/// <param name="At">When it takes effect, or <see langword="null"/> for the kind <c>none</c>.</param>
public sealed record Effect(string Kind, EffectTime? At)
{
    /// <summary>The kind of the effect that nothing changes.</summary>
    public const string NoneKind = "none";

    /// <summary>The kind of the effect that puts a level's saved state out of step.</summary>
    public const string StreamShiftKind = "stream-shift";

    /// <summary>The effect that nothing changes.</summary>
    public static Effect None { get; } = new(NoneKind, null);
}

/// <summary>
/// When an effect takes effect.
/// </summary>
public enum EffectTime
{
    /// <summary>From the next frame.</summary>
    Now,

    /// <summary>The next time the object handles an event.</summary>
    Event,

    /// <summary>At the scene's next reset.</summary>
    Reset,

    /// <summary>When the scene is left.</summary>
    Exit,

    /// <summary>On a frame the affected volume is in view.</summary>
    View,
}

/// <summary>
/// When a crash happens: between two stages of a run, at the next event the object handles, or on the first frame a
/// volume is in view.
/// </summary>
/// <param name="From">The first stage it can happen in.</param>
/// <param name="By">The stage it has happened by.</param>
public sealed record CrashWindow(CrashStage From, CrashStage By)
{
    /// <summary>A crash on the first frame the volume is in view.</summary>
    public static CrashWindow View { get; } = new(CrashStage.View, CrashStage.View);

    /// <summary>A crash at the next event the object handles.</summary>
    public static CrashWindow Event { get; } = new(CrashStage.Event, CrashStage.Event);
}

/// <summary>
/// A stage of a harness run that a crash window names.
/// </summary>
public enum CrashStage
{
    /// <summary>Play, up to the stable frame.</summary>
    Play,

    /// <summary>The scene's reset.</summary>
    Reset,

    /// <summary>Leaving the scene.</summary>
    Exit,

    /// <summary>Whichever of a reset and an exit comes first.</summary>
    Leave,

    /// <summary>The next event the object handles.</summary>
    Event,

    /// <summary>A frame the volume is in view.</summary>
    View,
}

/// <summary>
/// What backs an outcome's claim.
/// </summary>
public enum OutcomeStatus
{
    /// <summary>A harness run or a recording shows it.</summary>
    Observed,

    /// <summary>A reading of the executable shows it.</summary>
    Derived,

    /// <summary>Neither: it follows from BowlBuster's model alone.</summary>
    Modelled,
}
