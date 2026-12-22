using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>entry.was-set</c>: whether a pointer array's entry held a pointer before the landing.
/// </summary>
/// <remarks>
/// The scene's entity arrays are allocated for the most entities a scene can have (<c>0x18BE05</c>-<c>0x18BE94</c>), and the
/// entries past those it has stay null.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class EntryWasSet(PlatformProfile profile) : IPredicate
{
    /// <inheritdoc/>
    public string Name => "entry.was-set";

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context)
    {
        FieldBytes original = (context as FieldContext ?? throw new ArgumentException($"'{Name}' is a field's condition, and the render path has no field.", nameof(context))).Original;

        return original.Bytes is { } bytes ? ConditionValue.Of(bytes.Any(static part => part is not 0)) : ConditionValue.Missing(original.Reason!.Value);
    }
}
