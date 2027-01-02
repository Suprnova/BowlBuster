using BowlBuster.Catalog;
using BowlBuster.Landings;

namespace BowlBuster.Classification;

/// <summary>
/// What a landing does: what the render path does with the stale instance, and a classification of every field the
/// write touches.
/// </summary>
/// <param name="Landing">The landing.</param>
/// <param name="Render">The render path's classification.</param>
/// <param name="Fields">One classification per touched field, in address order.</param>
public sealed record LandingClassification(Landing Landing, RenderClassification Render, IReadOnlyList<FieldClassification> Fields)
{
    /// <summary>
    /// Everything the landing does: the render path's ruling, each field's, and that of each object a lookup slot loses.
    /// </summary>
    public IEnumerable<Ruling> Rulings => [Render, .. Fields, .. Fields.SelectMany(static touched => touched.Affected)];

    /// <summary>
    /// Whether the load can be a filler: the worst rating of its <see cref="Rulings"/>.
    /// </summary>
    public LandingRating Rating => Rulings.Max(static ruling => ruling.Rating);

    /// <summary>
    /// Whether the level's saved state is read out of step if the load resets.
    /// </summary>
    public bool ShiftsSave => Rulings.Any(static ruling => ruling.Effects.Any(static effect => effect.Kind is Effect.StreamShiftKind));
}

/// <summary>
/// Whether a load can be passed through, as a filler is: played without a reset, then left.
/// </summary>
public enum LandingRating
{
    /// <summary>Nothing happens unless the load resets.</summary>
    Clean,

    /// <summary>Something the landing does isn't known.</summary>
    Unknown,

    /// <summary>The landing crashes, may crash, or changes something without a reset.</summary>
    Unsafe,
}

/// <summary>
/// What a landing does to a field or to the render path: by a rule's outcome, or by the engine's own verdict.
/// </summary>
public abstract record Ruling
{
    /// <summary>
    /// The rule that classified it, or that stopped on a condition it couldn't evaluate; <see langword="null"/>
    /// for the engine's own verdict.
    /// </summary>
    public Rule? Rule { get; init; }

    /// <summary>The outcome that applied, or <see langword="null"/> when none did.</summary>
    public Outcome? Outcome { get; init; }

    /// <summary>The engine's verdict, when no outcome applied; <see langword="null"/> when one did, or a rule stopped.</summary>
    public EngineVerdict? Verdict { get; init; }

    /// <summary>What the landing does, every effect of the outcome.</summary>
    public IReadOnlyList<Effect> Effects { get; init; } = [];

    /// <summary>A crash a harness run shows, or <see langword="null"/>.</summary>
    public CrashWindow? Crash { get; init; }

    /// <summary>What isn't known, or <see langword="null"/>.</summary>
    public UnknownResult? Unknown { get; init; }

    /// <summary>
    /// What the ruling alone makes of the load. A suspected crash counts as a crash, and an effect at a reset as none.
    /// </summary>
    public LandingRating Rating => this switch
    {
        { Crash: not null } or { Unknown.Reason: RuleReader.SuspectedCrash } => LandingRating.Unsafe,
        _ when Effects.Any(static effect => effect is { Kind: not Effect.NoneKind, At: not EffectTime.Reset }) => LandingRating.Unsafe,
        { Unknown: not null } => LandingRating.Unknown,
        _ => LandingRating.Clean,
    };

    /// <summary>What backs the outcome's claim, or <see langword="null"/> when it claims nothing.</summary>
    public OutcomeStatus? Status { get; init; }

    /// <summary>Whether the outcome's evidence traces every step.</summary>
    public bool Traced { get; init; }

    /// <summary>
    /// The values of the conditions the outcome tested, in the order it tested them, then of the condition the rule
    /// covers and the predicates it shows, by name.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, ConditionValue>> Conditions { get; init; } = [];

    /// <summary>The hypotheses the field definitely matches.</summary>
    public IReadOnlyList<Hypothesis> Hypotheses { get; init; } = [];

    /// <summary>
    /// The ruling with everything an outcome of a rule says. A crash no harness run shows becomes a suspect.
    /// </summary>
    internal Ruling Applying(Rule rule, Outcome outcome)
    {
        OutcomeKey key = new(rule.Id, outcome.Id);
        UnknownResult? unknown = outcome.Unknown is { } reason ? new UnknownResult(reason, key, outcome.Suspect) : null;
        CrashWindow? crash = outcome.Crash;

        if (crash is not null && outcome.Status is not OutcomeStatus.Observed)
        {
            unknown ??= new UnknownResult(RuleReader.SuspectedCrash, key, crash);
            crash = null;
        }

        return this with { Rule = rule, Outcome = outcome, Effects = outcome.Effects, Crash = crash, Unknown = unknown, Status = outcome.Status, Traced = outcome.Traced };
    }
}

/// <summary>
/// What a landing does to one field.
/// </summary>
/// <param name="Field">The field.</param>
/// <param name="Target">What the field is to the classifier.</param>
/// <param name="Written">Which value the landing writes, as the <c>written</c> condition gives it.</param>
/// <param name="Write">How much of the field it writes, as the <c>write</c> condition gives it.</param>
public sealed record FieldClassification(LandingField Field, FieldTarget Target, string Written, string Write) : Ruling
{
    /// <summary>The field's bytes after the landing, or why they can't be known.</summary>
    public required FieldBytes Value { get; init; }

    /// <summary>The field's bytes before the landing, or why they can't be known.</summary>
    public required FieldBytes Original { get; init; }

    /// <summary>
    /// For a lookup slot, the objects whose lookups the write changes, each classified on
    /// <see cref="CatalogNames.LookupUnfindable"/> or <see cref="CatalogNames.LookupInvalid"/>; otherwise empty.
    /// </summary>
    public IReadOnlyList<FieldClassification> Affected { get; init; } = [];
}

/// <summary>
/// What the render path does with the stale instance, classified once per landing by the <c>render</c> region's rules.
/// </summary>
public sealed record RenderClassification : Ruling;

/// <summary>
/// Something not known about a field, as a work item.
/// </summary>
/// <param name="Reason">The unknown reason, as the vocabulary declares it.</param>
/// <param name="Key">What the unknown is grouped by across landings.</param>
/// <param name="Suspect">When a suspected crash would happen, for <c>suspected-crash</c>; otherwise <see langword="null"/>.</param>
public sealed record UnknownResult(string Reason, UnknownKey Key, CrashWindow? Suspect = null);

/// <summary>
/// What an unknown is grouped by, so every landing that hits the same work item lists it once.
/// </summary>
public abstract record UnknownKey;

/// <summary>
/// A field of a type: for <c>no-rule</c>, <c>unnamed-field</c>, <c>no-original-bytes</c> and <c>volatile-original</c>.
/// </summary>
/// <param name="Region">The region.</param>
/// <param name="Type">The most specific type.</param>
/// <param name="Field">The field, or its offset as <c>+0x24</c> where no layout names it.</param>
public sealed record FieldKey(string Region, string Type, string Field) : UnknownKey;

/// <summary>
/// An allocation site: for <c>unknown-region</c>, and memory rebuilt every frame outside a named field.
/// </summary>
/// <param name="Caller">The return address of the block's allocation.</param>
public sealed record CallerKey(uint Caller) : UnknownKey;

/// <summary>
/// An outcome of a rule: for every unknown an outcome names, such as <c>untraced-reader</c> or <c>suspected-crash</c>.
/// </summary>
/// <param name="Rule">The rule's ID.</param>
/// <param name="Outcome">The outcome's ID.</param>
public sealed record OutcomeKey(string Rule, string Outcome) : UnknownKey;

/// <summary>
/// A predicate on a platform: for <c>no-predicate</c>.
/// </summary>
/// <param name="Predicate">The predicate's name.</param>
/// <param name="Platform">The platform it has no implementation on.</param>
public sealed record PredicateKey(string Predicate, string Platform) : UnknownKey;
