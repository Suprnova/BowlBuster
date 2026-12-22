using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// A predicate on the ID of the live object the field belongs to, or whose lookup the field changes.
/// </summary>
/// <param name="profile">The platform.</param>
/// <param name="name">The predicate's name.</param>
internal abstract class ObjectIdPredicate(PlatformProfile profile, string name) : IPredicate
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
        if (context is not FieldContext { Target: RuleTarget { Owner: var owner }, Field.Region.Block: { } block })
            throw new ArgumentException($"'{name}' is a condition on an object, and the context has none.", nameof(context));

        return owner.Id is { } id && ValueOf(id, context.Landing.Memory, block.Position) is { } value ? value : ConditionValue.Missing(Unavailable.NoOriginalBytes);
    }

    /// <summary>
    /// Computes the predicate, or gives <see langword="null"/> when the load's capture doesn't hold what it reads.
    /// </summary>
    protected abstract ConditionValue? ValueOf(uint id, LandingMemory memory, int position);
}
