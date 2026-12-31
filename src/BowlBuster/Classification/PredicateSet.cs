using BowlBuster.Catalog;
using BowlBuster.Classification.Conditions;
using BowlBuster.Platforms;

namespace BowlBuster.Classification;

/// <summary>
/// One platform's implementation of a predicate the catalog declares.
/// </summary>
/// <remarks>
/// Its documentation cites the addresses in the platform's executable it rests on.
/// </remarks>
public interface IPredicate
{
    /// <summary>
    /// The name the catalog tests the predicate by, as <see cref="Predicates.All"/> declares it.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The platform it is implemented for.
    /// </summary>
    string Platform { get; }

    /// <summary>
    /// Computes the predicate for a field.
    /// </summary>
    /// <param name="context">The landing, and for a field's condition, a <see cref="FieldContext"/> with the field.</param>
    /// <returns>One of the values the predicate is declared with, or the reason it can't be computed.</returns>
    ConditionValue Evaluate(ConditionContext context);
}

/// <summary>
/// Every condition an outcome can test, as the classifier computes it: what was written, how much of the field, the
/// platform and the scene, and the predicates implemented on each platform.
/// </summary>
public sealed class PredicateSet
{
    private readonly Dictionary<string, ConditionValues> declared;
    private readonly Dictionary<(string Name, string Platform), IPredicate> implemented;

    /// <summary>
    /// Builds the set from the predicates the catalog declares.
    /// </summary>
    /// <param name="implementations">The implementations, at most one per predicate and platform.</param>
    /// <exception cref="ArgumentException">An implementation is of an undeclared predicate, or two are of the same predicate and platform.</exception>
    public PredicateSet(IEnumerable<IPredicate> implementations)
        : this(Predicates.All, implementations)
    {
    }

    internal PredicateSet(IEnumerable<PredicateDeclaration> declarations, IEnumerable<IPredicate> implementations)
    {
        ArgumentNullException.ThrowIfNull(implementations);
        declared = declarations.ToDictionary(static declaration => declaration.Name, static declaration => declaration.Values, StringComparer.Ordinal);
        implemented = [];

        foreach (IPredicate predicate in implementations)
        {
            if (!declared.ContainsKey(predicate.Name))
                throw new ArgumentException($"No predicate '{predicate.Name}' is declared.", nameof(implementations));
            if (!implemented.TryAdd((predicate.Name, predicate.Platform), predicate))
                throw new ArgumentException($"'{predicate.Name}' has more than one implementation on {predicate.Platform}.", nameof(implementations));
        }
    }

    /// <summary>
    /// The predicates as the library implements them.
    /// </summary>
    public static PredicateSet Library { get; } = new(
    [
        new BucketAdd(PlatformProfile.XboxNtscU),
        new GetsExitEvents(PlatformProfile.XboxNtscU),
        new HasVtable(PlatformProfile.XboxNtscU),
        new Links(PlatformProfile.XboxNtscU),
        new SavedBits(PlatformProfile.XboxNtscU),
        new HandlerReadsVtable(PlatformProfile.XboxNtscU),
        FlagChange.Moving(PlatformProfile.XboxNtscU),
        FlagChange.Enabled(PlatformProfile.XboxNtscU),
        FlagChange.Persistent(PlatformProfile.XboxNtscU),
        new PersistenceWidth(PlatformProfile.XboxNtscU),
        new StreamDownstream(PlatformProfile.XboxNtscU),
        new ValueNamesObject(PlatformProfile.XboxNtscU),
        new AssetIsSaved(PlatformProfile.XboxNtscU),
        new ConditionReadsObject(PlatformProfile.XboxNtscU),
        new TriggerIsBox(PlatformProfile.XboxNtscU),
        new TriggerIsScanned(PlatformProfile.XboxNtscU),
        new SoundIsAttached(PlatformProfile.XboxNtscU),
        new ModelSpecialCase(PlatformProfile.XboxNtscU),
        new CastsShadow(PlatformProfile.XboxNtscU),
        new MechMotion(PlatformProfile.XboxNtscU),
        new MechField(PlatformProfile.XboxNtscU),
        new DriveUpdate(PlatformProfile.XboxNtscU),
        new EntityUpdate(PlatformProfile.XboxNtscU),
        new EntityMoves(PlatformProfile.XboxNtscU),
        new HasDriver(PlatformProfile.XboxNtscU),
        new HasModel(PlatformProfile.XboxNtscU),
        new BoundIsBox(PlatformProfile.XboxNtscU),
        new FoundByName(PlatformProfile.XboxNtscU),
        new RingControlled(PlatformProfile.XboxNtscU),
        new ObjectEvents(PlatformProfile.XboxNtscU),
        new RoleInMenu(PlatformProfile.XboxNtscU),
        new FieldWasSet(PlatformProfile.XboxNtscU),
        new WalkSkipsObject(PlatformProfile.XboxNtscU),
        new ModelIsFree(PlatformProfile.XboxNtscU),
        new ModelVisibility(PlatformProfile.XboxNtscU),
        new HasSkeleton(PlatformProfile.XboxNtscU),
    ]);

    /// <summary>
    /// Evaluates a condition.
    /// </summary>
    /// <param name="condition">The condition's name.</param>
    /// <param name="context">The landing, and for a field's condition, a <see cref="FieldContext"/> with the field.</param>
    /// <returns>The condition's value, or <see cref="Unavailable.NoPredicate"/> for a predicate with no implementation on the landing's platform.</returns>
    /// <exception cref="ArgumentException">No condition has the name, or it is a field's and the context has no field.</exception>
    /// <exception cref="InvalidOperationException">The predicate gave a value it isn't declared with.</exception>
    public ConditionValue Evaluate(string condition, ConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(context);

        ConditionValue? builtIn = condition switch
        {
            CatalogNames.Written => ConditionValue.Of(FieldOf(context, condition).Written),
            CatalogNames.Write => ConditionValue.Of(FieldOf(context, condition).Write),
            CatalogNames.Platform => ConditionValue.Of(context.Platform),
            CatalogNames.Scene => ConditionValue.Of(context.Scene),
            _ => null,
        };
        if (builtIn is { } known) return known;

        if (!declared.TryGetValue(condition, out ConditionValues? values)) throw new ArgumentException($"There is no condition '{condition}'.", nameof(condition));
        if (!implemented.TryGetValue((condition, context.Platform), out IPredicate? predicate)) return ConditionValue.Missing(Unavailable.NoPredicate);

        ConditionValue value = predicate.Evaluate(context);
        return value.Value is null || values.Accepts(value.Value)
            ? value
            : throw new InvalidOperationException($"'{predicate.Name}' on {predicate.Platform} gave '{value.Value}', which it isn't declared with.");
    }

    private static FieldContext FieldOf(ConditionContext context, string condition) =>
        context as FieldContext ?? throw new ArgumentException($"'{condition}' is a field's condition, and the render path has no field.", nameof(context));
}
