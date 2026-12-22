using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>model.visibility</c>: whether the renderer draws the model, before the landing and after it.
/// </summary>
/// <remarks>
/// <c>xModelBucket_Add</c> returns unless flag <c>0x1</c> is set and <c>0x400</c> is clear (<c>0x183FFB</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class ModelVisibility(PlatformProfile profile) : ModelInstancePredicate(profile, "model.visibility")
{
    private const uint Tested = 0x401;
    private const uint Drawn = 0x1;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(WrittenRecord instance) =>
        ConditionValue.Of((IsDrawn(instance.Before("flags")), IsDrawn(instance.After("flags"))) switch
        {
            (true, true) => "drawn",
            (false, false) => "undrawn",
            (false, true) => "appears",
            (true, false) => "disappears",
        });

    private static bool IsDrawn(uint flags) => (flags & Tested) is Drawn;
}
