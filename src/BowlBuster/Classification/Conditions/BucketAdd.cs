using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>render.bucket-add</c>: what the render does with the stale instance.
/// </summary>
/// <remarks>
/// <para>
/// <c>xModelBucket_Add</c> (<c>0x183FF0</c>) returns unless the instance's flags, masked with <c>0x401</c>, are 1.
/// It then calls <c>0x183A50</c>, which branches on the bone count.
/// </para>
/// <para>
/// A bone count other than zero sends the instance to the frustum cull (<c>0x183600</c>). Once its box is in view,
/// <c>0x1B58D0</c> writes a sphere of 16 bytes at <c>data + 0x2C</c>. A box with an infinity or a NaN in it is always in
/// view, because no comparison with a plane puts it outside.
/// </para>
/// <para>
/// A bone count of zero sends it to <c>0x1B57E0</c>, which reads the sphere at <c>data + 0x1C</c>, transforms it by the
/// matrix at <c>mat</c> and writes the result at <c>data + 0x2C</c>, in view or not.
/// </para>
/// <para>
/// Above the load's heap the instance is the origin's own, until an earlier filler's heap reaches it. From then on the
/// render reads what that filler left there, which no capture of this load holds.
/// </para>
/// </remarks>
/// <param name="profile">The platform.</param>
public sealed class BucketAdd(PlatformProfile profile) : IPredicate
{
    private const uint DrawnMask = 0x401;
    private const uint Drawn = 1;
    private const uint SphereSize = 0x10;
    private const uint LocalSphere = 0x1C;
    private const uint MatrixSize = 0x3C;

    /// <summary>
    /// The offset from the instance's <c>data</c> of the sphere the render writes.
    /// </summary>
    internal const uint WorldSphere = 0x2C;

    /// <inheritdoc/>
    public string Name => "render.bucket-add";

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ConditionValue.Of(ValueOf(context));
    }

    private string ValueOf(ConditionContext context)
    {
        if (context.Landing.Sphere.Address >= context.Landing.Heap.Top) return ReadsLeftovers(context.Landing) ? "no-original-bytes" : "above-heap";

        StaleInstance instance = new(context.Landing, profile);

        if (instance.Read("flags", out uint flags) is { } noFlags) return Unread(noFlags);
        if ((flags & DrawnMask) is not Drawn) return "returns";
        if (instance.Read("boneCount", out uint bones) is { } noBones) return Unread(noBones);
        if (instance.ReadPointer("data", out uint data) is { } noData) return Unread(noData);

        bool? writes = profile.Memory.CanWrite(unchecked(data + WorldSphere), SphereSize);
        if (bones is not 0) return writes is false && instance.HoldsNonFinite("box") ? "in-view-faults" : Named("culled", writes);

        if (instance.ReadPointer("mat", out uint matrix) is { } noMatrix) return Unread(noMatrix);

        bool?[] steps = [profile.Memory.CanRead(unchecked(data + LocalSphere), SphereSize), profile.Memory.CanRead(matrix, MatrixSize), writes];
        return Named("unculled", steps.Contains(false) ? false : steps.Contains(null) ? null : true);
    }

    private static bool ReadsLeftovers(Landing landing) => landing.Words.Any(static word => word is { Word.Written: null, Region.Block: not null });

    private static string Named(string path, bool? succeeds) => succeeds switch
    {
        true => $"{path}-writes",
        false => $"{path}-faults",
        null => "unsettled",
    };

    private static string Unread(Unavailable reason) => reason is Unavailable.VolatileOriginal ? "volatile" : "no-original-bytes";
}
