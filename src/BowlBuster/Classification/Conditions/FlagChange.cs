using BowlBuster.Landings;
using BowlBuster.Platforms;
using EvilHop.Assets;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>flag.moving</c>, <c>flag.enabled</c> and <c>flag.persistent</c>: what the landing does to one flag, of the live
/// object the field belongs to, or of the asset flags the field is.
/// </summary>
/// <remarks>
/// The dispatch tests Enabled before it calls a handler (<c>0x15E1A4</c>) and before it walks links (<c>0x15E200</c>). The
/// save (<c>0x69730</c>) and the load (<c>0x69BC0</c>) test Persistent. The shared entity update tests the moving bit of
/// live <c>+0x1A</c> (<c>0x17AFE0</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
/// <param name="name">The predicate's name.</param>
/// <param name="field">The live field that holds the flag.</param>
/// <param name="bit">The flag's bit, the same in the live field and in the asset's.</param>
internal sealed class FlagChange(PlatformProfile profile, string name, string field, uint bit) : IPredicate
{
    /// <inheritdoc/>
    public string Name => name;

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <summary>
    /// <c>flag.moving</c> on a platform.
    /// </summary>
    public static FlagChange Moving(PlatformProfile profile) => new(profile, "flag.moving", "flags", (uint)EntityFlags.Stackable);

    /// <summary>
    /// <c>flag.enabled</c> on a platform.
    /// </summary>
    public static FlagChange Enabled(PlatformProfile profile) => new(profile, "flag.enabled", "baseFlags", (uint)LiveBaseBits.Enabled);

    /// <summary>
    /// <c>flag.persistent</c> on a platform.
    /// </summary>
    public static FlagChange Persistent(PlatformProfile profile) => new(profile, "flag.persistent", "baseFlags", (uint)LiveBaseBits.Persistent);

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context) => context switch
    {
        FieldContext { Field.Name: LiveObjectName held } live => OfLive(new LiveObject(live, held)),
        FieldContext { Field.Name: LayerAssetName } asset => OfAsset(asset),
        _ => throw new ArgumentException($"'{name}' is a condition on a live object or an asset's flags, and the context has neither.", nameof(context)),
    };

    private ConditionValue OfLive(LiveObject live)
    {
        string change = Change(live.Before(field), live.After(field));
        return live.Missing is { } reason ? ConditionValue.Missing(reason) : ConditionValue.Of(change);
    }

    private ConditionValue OfAsset(FieldContext flags) => flags switch
    {
        { Original.Reason: { } reason } => ConditionValue.Missing(reason),
        { Original.Bytes: { } before, Value.Bytes: { } after } => ConditionValue.Of(Change(before[0], after[0])),
        _ => throw new InvalidOperationException("Bytes with no reason to be missing are there."),
    };

    private string Change(uint before, uint after) => ((before & bit) is not 0, (after & bit) is not 0) switch
    {
        (false, true) => "gained",
        (true, false) => "lost",
        _ => "same",
    };
}
