using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// A predicate on the model instance the field belongs to.
/// </summary>
/// <param name="profile">The platform.</param>
/// <param name="name">The predicate's name.</param>
internal abstract class ModelInstancePredicate(PlatformProfile profile, string name) : IPredicate
{
    /// <inheritdoc/>
    public string Name => name;

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context)
    {
        if (context is not FieldContext { Field: { Name: ModelInstanceName held } touched } field)
            throw new ArgumentException($"'{name}' is a condition on a model instance, and the context has none.", nameof(context));

        WrittenRecord instance = new(field, touched.Address - held.OffsetInInstance, profile.Pools.InstanceFields);
        ConditionValue value = ValueOf(instance);

        return instance.Missing is { } reason ? ConditionValue.Missing(reason) : value;
    }

    /// <summary>
    /// Computes the predicate. Its result is dropped when a value it read can't be known.
    /// </summary>
    protected abstract ConditionValue ValueOf(WrittenRecord instance);
}
