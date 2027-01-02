using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Buffers.Binary;

namespace BowlBuster.Classification;

/// <summary>
/// The model instance the game still renders through the stale pointer: whatever lies there, read as an instance's fields.
/// </summary>
internal sealed class StaleInstance(Landing landing, PlatformProfile profile)
{
    /// <summary>
    /// The address of one of the instance's fields.
    /// </summary>
    public uint AddressOf(string field) => landing.Sphere.Address + FieldNamed(field).Offset;

    /// <summary>
    /// Reads a field's value before the write, as a little-endian number.
    /// </summary>
    /// <returns><see langword="null"/>, or the reason the value can't be known.</returns>
    public Unavailable? Read(string field, out uint value)
    {
        value = 0;
        FieldBytes read = FieldBytes.Read(landing.Memory, AddressOf(field), FieldNamed(field).Size);
        if (read.Bytes is not { } bytes) return read.Reason;

        byte[] word = new byte[sizeof(uint)];
        for (int index = 0; index < bytes.Count; index++) word[index] = bytes[index];
        value = BinaryPrimitives.ReadUInt32LittleEndian(word);
        return null;
    }

    /// <summary>
    /// Reads what a pointer field holds in the simulated load.
    /// </summary>
    /// <returns><see langword="null"/>, or the reason the value can't be known.</returns>
    public Unavailable? ReadPointer(string field, out uint value)
    {
        if (Read(field, out value) is { } reason) return reason;
        if (landing.Memory.Follow(AddressOf(field), value) is not { } followed) return Unavailable.NoOriginalBytes;

        value = followed;
        return null;
    }

    /// <summary>
    /// Whether a field of floats holds an infinity or a NaN before the write. It is <see langword="false"/> when the
    /// field's bytes can't be known.
    /// </summary>
    public bool HoldsNonFinite(string field) =>
        FieldBytes.Read(landing.Memory, AddressOf(field), FieldNamed(field).Size).Bytes is { } bytes
        && bytes.Chunk(sizeof(float)).Any(static value => !float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(value)));

    private LiveField FieldNamed(string name) => profile.Pools.InstanceFields.Single(field => field.Name == name);
}
