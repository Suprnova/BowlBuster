using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>stream.downstream</c>: which objects the scene saves after the asset's.
/// </summary>
/// <remarks>
/// The save (<c>0x69730</c>) and the load (<c>0x69BC0</c>) walk the base array in order and take the persistent objects.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class StreamDownstream(PlatformProfile profile) : AssetPredicate(profile, "stream.downstream")
{
    private const byte TaskBox = 0x35;
    private const byte RaceTimer = 0x6D;

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset) => SceneOf(field)?.SavedAfter(asset.Asset.Id) is { } types
        ? ConditionValue.Of((types.Contains(TaskBox), types.Contains(RaceTimer)) switch
        {
            (true, true) => "both",
            (true, false) => "task-boxes",
            (false, true) => "race-timers",
            _ => types.Count is 0 ? "none" : "other",
        })
        : null;
}
