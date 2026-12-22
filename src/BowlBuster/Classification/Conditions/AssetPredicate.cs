using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// A predicate on the asset the field belongs to.
/// </summary>
/// <param name="profile">The platform.</param>
/// <param name="name">The predicate's name.</param>
internal abstract class AssetPredicate(PlatformProfile profile, string name) : IPredicate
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
    public ConditionValue Evaluate(ConditionContext context) => context is FieldContext { Field.Name: LayerAssetName asset } field
        ? ValueOf(field, asset) ?? ConditionValue.Missing(Unavailable.NoOriginalBytes)
        : throw new ArgumentException($"'{name}' is a condition on an asset, and the context has none.", nameof(context));

    /// <summary>
    /// Computes the predicate, or gives <see langword="null"/> when nothing holds what it reads.
    /// </summary>
    protected abstract ConditionValue? ValueOf(FieldContext field, LayerAssetName asset);

    /// <summary>
    /// The scene of the load the asset is in, or <see langword="null"/> when the load has no capture.
    /// </summary>
    protected SceneObjects? SceneOf(FieldContext field) => SceneObjects.Of(field.Landing.Memory, field.Field.Region.Block!.Value.Position, profile);
}
