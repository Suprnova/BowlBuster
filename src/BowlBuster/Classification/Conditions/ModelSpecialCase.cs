using BowlBuster.Landings;
using BowlBuster.Platforms;
using EvilHop.Common;
using System.Buffers.Binary;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>model.special-case</c>: what the game does only for objects with the model the asset named before the landing. It
/// is <c>carried</c> for a model the player can pick up, <c>thrown</c> for a crate's that lands in a way of its own when
/// thrown, <c>boxed</c> for the one that a reset gives a box of its own, and <c>gathered</c> for the one that a boss's
/// reset collects.
/// </summary>
/// <remarks>
/// The models that can be picked up are the rows of the table at <c>0x2B6E78</c> whose handler is <c>0x2B6E48</c>, and
/// each row matches its model's name and that of its model info (<c>0x60D60</c>). The thrown ones are the rows whose first
/// function, which runs when the object hits something, isn't the default row's (<c>0x6C6B0</c>). The boxed model's ID is at
/// <c>0x2C4310</c> (<c>0x7B0FB</c>), and the gathered model's is in the code (<c>0x1190D6</c>).
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class ModelSpecialCase(PlatformProfile profile) : AssetPredicate(profile, "model.special-case")
{
    private static readonly HashSet<uint> Carried = RowsOf(
        "fruit_freezy",
        "fruit_freezy_bind",
        "fruit_glow_blue",
        "fruit_glow_green",
        "fruit_glow_orange",
        "fruit_glow_red",
        "fruit_glow_yellow",
        "fruit_throw",
        "fruit_throw_bind");

    private static readonly HashSet<uint> Thrown = RowsOf("crate_wood_bind", "crate_explode_bind", "crate_steel_bind");

    private static readonly uint Boxed = IdOf("checkpoint_bind");
    private static readonly uint Gathered = IdOf("crowd_bucket_bind");

    /// <inheritdoc/>
    protected override ConditionValue? ValueOf(FieldContext field, LayerAssetName asset) => field.Original.Bytes is { } original
        ? ConditionValue.Of(CaseOf(BinaryPrimitives.ReadUInt32LittleEndian([.. original])))
        : ConditionValue.Missing(field.Original.Reason!.Value);

    private static string CaseOf(uint model) =>
        Carried.Contains(model) ? "carried"
        : Thrown.Contains(model) ? "thrown"
        : model == Boxed ? "boxed"
        : model == Gathered ? "gathered"
        : "none";

    private static HashSet<uint> RowsOf(params string[] names) => [.. names.SelectMany(static name => new[] { IdOf(name), IdOf($"{name}.MINF") })];

    private static uint IdOf(string name) => AssetId.FromName(name).Value;
}
