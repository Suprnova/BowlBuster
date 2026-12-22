using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>flag.enabled</c>: what the landing does to the Enabled bit of the object's <c>baseFlags</c>.
/// </summary>
/// <remarks>
/// The dispatch tests the bit before it calls a handler (<c>0x15E1A4</c>) and before it walks links (<c>0x15E200</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class FlagEnabled(PlatformProfile profile) : LiveObjectPredicate(profile, "flag.enabled")
{
    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live) => ConditionValue.Of((IsEnabled(live.Before("baseFlags")), IsEnabled(live.After("baseFlags"))) switch
    {
        (false, true) => "gained",
        (true, false) => "lost",
        _ => "same",
    });

    private static bool IsEnabled(uint flags) => ((LiveBaseBits)flags).HasFlag(LiveBaseBits.Enabled);
}
