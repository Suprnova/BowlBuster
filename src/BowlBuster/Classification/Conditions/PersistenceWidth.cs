using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Globalization;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>persistence.width</c>: how many bits of its scene's saved state the asset's Persistent flag decides: its object's
/// type's width, or 0 when the type saves nothing or is saved whatever the flag, or <c>unknown</c> when the width isn't
/// known.
/// </summary>
/// <remarks>
/// The live object keeps the type its asset had when the scene was built, and the load (<c>0x69BC0</c>) takes each
/// persistent object's bits by its live type. Every reset makes a race timer persistent (<c>0x59820</c>) after it copies
/// the asset's flags (<c>0x67726</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class PersistenceWidth(PlatformProfile profile) : AssetPredicate(profile, "persistence.width")
{
    private const uint BaseTypeOffset = 0x4;
    private const byte RaceTimer = 0x6D;

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset) =>
        FieldBytes.Read(field.Landing.Memory, field.Field.Address - asset.OffsetInAsset + BaseTypeOffset, 1).Bytes is [var type]
            ? ConditionValue.Of(type is RaceTimer ? "0" : Profile.Live.Find(type)?.SavedBits?.ToString(CultureInfo.InvariantCulture) ?? "unknown")
            : null;
}
