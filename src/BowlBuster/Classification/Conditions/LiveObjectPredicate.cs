using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// A predicate on the live object the field belongs to.
/// </summary>
/// <param name="profile">The platform.</param>
/// <param name="name">The predicate's name.</param>
internal abstract class LiveObjectPredicate(PlatformProfile profile, string name) : IPredicate
{
    /// <inheritdoc/>
    public string Name => name;

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <summary>
    /// The platform.
    /// </summary>
    protected PlatformProfile Profile => profile;

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context)
    {
        LiveObject live = new(context as FieldContext ?? throw new ArgumentException($"'{name}' is a field's condition, and the render path has no field.", nameof(context)));
        ConditionValue value = ValueOf(live);

        return live.Missing is { } reason ? ConditionValue.Missing(reason) : value;
    }

    /// <summary>
    /// Computes the predicate. Its result is dropped when a value it read can't be known.
    /// </summary>
    protected abstract ConditionValue ValueOf(LiveObject live);
}
