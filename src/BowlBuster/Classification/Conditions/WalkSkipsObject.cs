using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>walk.skips-object</c>: whether the landing leaves a walk record marked as already read.
/// </summary>
/// <remarks>
/// <c>0x1893B0</c> reads a record's object only while flag <c>0x20000</c> is clear, and then sets it (<c>0x189441</c>-
/// <c>0x189466</c>). Flag <c>0x10000</c> puts the read off by one pass.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class WalkSkipsObject(PlatformProfile profile) : IPredicate
{
    private const uint AlreadyRead = 0x20000;

    /// <inheritdoc/>
    public string Name => "walk.skips-object";

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context)
    {
        if (context is not FieldContext { Field: { Name: WalkRecordName { Field: { } named } } touched } field)
            throw new ArgumentException($"'{Name}' is a condition on a walk record, and the context has none.", nameof(context));

        WrittenRecord record = new(field, touched.Address - named.Offset, profile.Scene.WalkRecord.Fields);
        uint flags = record.After("flags");

        return record.Missing is { } reason ? ConditionValue.Missing(reason) : ConditionValue.Of((flags & AlreadyRead) is not 0);
    }
}
