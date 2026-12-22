using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>field.was-set</c>: whether the field held anything but 0 before the landing.
/// </summary>
/// <param name="profile">The platform.</param>
internal sealed class FieldWasSet(PlatformProfile profile) : IPredicate
{
    /// <inheritdoc/>
    public string Name => "field.was-set";

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context)
    {
        FieldBytes original = (context as FieldContext ?? throw new ArgumentException($"'{Name}' is a field's condition, and the render path has no field.", nameof(context))).Original;

        return original.Bytes is { } bytes ? ConditionValue.Of(bytes.Any(static part => part is not 0)) : ConditionValue.Missing(original.Reason!.Value);
    }
}
