using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Buffers.Binary;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>value-names-object</c>: whether an asset of the load has the ID the landing leaves in the field.
/// </summary>
/// <remarks>
/// The game looks an object up by ID in the scene's lookup table (<c>0x5CC80</c>), which holds only the load's assets.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class ValueNamesObject(PlatformProfile profile) : AssetPredicate(profile, "value-names-object")
{
    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset) =>
        field.Landing.Memory is { HasAssets: true } memory && field.Value.Bytes is { Count: sizeof(uint) } id
            ? ConditionValue.Of(memory.FindAsset(BinaryPrimitives.ReadUInt32LittleEndian([.. id]), field.Field.Region.Block!.Value.Position) is not null)
            : null;
}
