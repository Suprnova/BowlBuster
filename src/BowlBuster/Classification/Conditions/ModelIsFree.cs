using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Buffers.Binary;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>model.is-free</c>: whether the instance is a pool's and no model uses it.
/// </summary>
/// <remarks>
/// A pool keeps its free instances in a list, from its header's <c>+0x8</c> through each instance's first word. Freeing one
/// only links it in (<c>0x182C1E</c>-<c>0x182C23</c>), so it holds its old fields until <c>0x186580</c> hands it out again.
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class ModelIsFree(PlatformProfile profile) : IPredicate
{
    /// <inheritdoc/>
    public string Name => "model.is-free";

    /// <inheritdoc/>
    public string Platform => profile.Platform;

    /// <inheritdoc/>
    public ConditionValue Evaluate(ConditionContext context)
    {
        if (context is not FieldContext { Field: { Name: ModelInstanceName held, Region.Block: { } block } field })
            throw new ArgumentException($"'{Name}' is a condition on a model instance, and the context has none.", nameof(context));

        if (held.Pool is not { } shape) return ConditionValue.Of(false);

        LandingMemory memory = context.Landing.Memory;
        uint instance = field.Address - held.OffsetInInstance;
        uint link = block.Address + profile.Pools.MatrixBytes(shape) + profile.Pools.HeaderFields.Single(static named => named.Name is "freeList").Offset;

        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        for (int walked = 0; walked <= shape.Count; walked++)
        {
            if (memory.Read(link, bytes) is null) return ConditionValue.Missing(Unavailable.NoOriginalBytes);

            uint next = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            if (next is 0) break;
            if (memory.Follow(link, next) is not { } followed) return ConditionValue.Missing(Unavailable.NoOriginalBytes);
            if (followed == instance) return ConditionValue.Of(true);

            link = followed;
        }

        return ConditionValue.Of(false);
    }
}
