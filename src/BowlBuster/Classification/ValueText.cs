using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;

namespace BowlBuster.Classification;

/// <summary>
/// Prints a field's bytes before and after a landing.
/// </summary>
internal sealed class ValueText(PlatformProfile profile, LandingMemory memory, Detail detail)
{
    public const string Unknown = "unknown";

    /// <summary>
    /// Bytes as little-endian <c>0x</c> words separated by spaces, with <c>??</c> for a byte that isn't known.
    /// </summary>
    public static string Words(IReadOnlyList<byte?> bytes) =>
        string.Join(' ', bytes.Chunk(sizeof(uint)).Select(static word => $"0x{string.Concat(Enumerable.Reverse(word).Select(static value => value is { } known ? Hex(known, 2) : "??"))}"));

    public string Original(FieldClassification field) => Print(field.Field, Known(field.Field, field.Original, []));

    public string Value(FieldClassification field) => Print(field.Field, Known(field.Field, field.Value, field.Field.Writes));

    private static byte?[] Known(LandingField field, FieldBytes bytes, IReadOnlyList<FieldWrite> writes)
    {
        if (bytes.Bytes is { } all) return [.. all.Select(static value => (byte?)value)];

        byte?[] known = new byte?[field.Size];
        foreach (FieldWrite write in writes)
            for (int index = 0; index < write.Bytes.Count; index++) known[write.FieldOffset + index] = write.Bytes[index];

        return known;
    }

    private string Print(LandingField field, byte?[] bytes)
    {
        string words = Words(bytes);
        if (detail is Detail.Hex) return words;

        byte[] known = [.. bytes.OfType<byte>()];
        if (known is []) return Unknown;

        bool isWhole = known.Length == bytes.Length;
        string typed = isWhole ? Typed(field, known, words) : Unknown;

        return detail is Detail.Brief || typed.Contains(words, StringComparison.Ordinal) || (isWhole && field.Kind is ValueKind.Address)
            ? typed
            : $"{typed} ({words})";
    }

    private string Typed(LandingField field, byte[] bytes, string words)
    {
        int size = (int)field.Kind.ValueSize((uint)bytes.Length);
        if (field.Kind is ValueKind.Bytes || field.Name is LookupEntryName { IsPointer: false } || bytes.Length % size is not 0) return words;

        string[] values = [.. bytes.Chunk(size).Select(value => One(field, value))];
        return values is [var only] ? only : $"[{string.Join(", ", values)}]";
    }

    private string One(LandingField field, byte[] value) => field.Kind switch
    {
        ValueKind.F32 => Float(value),
        ValueKind.Vector2 or ValueKind.Vector3 or ValueKind.Rgb or ValueKind.Rgba => $"({string.Join(", ", value.Chunk(sizeof(float)).Select(Float))})",
        ValueKind.Rgb24 or ValueKind.Rgba32 => $"({string.Join(", ", value)})",
        ValueKind.S8 => Decimal((sbyte)value[0]),
        ValueKind.S16 => Decimal(BinaryPrimitives.ReadInt16LittleEndian(value)),
        ValueKind.S32 => Decimal(BinaryPrimitives.ReadInt32LittleEndian(value)),
        ValueKind.U8 or ValueKind.U16 or ValueKind.U32 => Decimal(Number(value)),
        ValueKind.AssetId => Asset((uint)Number(value), field.Region.Block),
        ValueKind.Address => Number(value) is 0 ? "null" : Hexadecimal(value),
        ValueKind.BaseType => profile.Live.Find(value[0])?.Name ?? Hexadecimal(value),
        ValueKind.Enum when Values(field) is { } names => Enum.GetName(names, Enum.ToObject(names, Number(value))) ?? Hexadecimal(value),
        ValueKind.Flags when Values(field) is { } names => Bits(names, Number(value), value.Length),
        ValueKind.Flags or ValueKind.Enum => Hexadecimal(value),
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    private string Asset(uint id, PlacedBlock? block)
    {
        string number = $"0x{Hex(id, 8)}";
        if (!memory.HasAssets || block is not { } held) return number;

        return memory.FindAsset(id, held.Position) is not { } asset ? $"{number} (no asset)" : asset.Name is "" ? number : asset.Name;
    }

    private static Type? Values(LandingField field) => field.Name?.InField?.Field.Values;

    private static string Bits(Type names, ulong value, int size)
    {
        if (value is 0) return "None";

        ulong left = value;
        List<string> set = [];
        for (int bit = 0; bit < size * 8; bit++)
        {
            ulong flag = 1UL << bit;
            if ((value & flag) is 0 || Enum.GetName(names, Enum.ToObject(names, flag)) is not { } name) continue;

            set.Add(name);
            left &= ~flag;
        }

        if (left is not 0) set.Add($"0x{Hex(left, size * 2)}");
        return string.Join(" | ", set);
    }

    private static ulong Number(byte[] value)
    {
        Span<byte> padded = stackalloc byte[sizeof(ulong)];
        padded.Clear();
        value.CopyTo(padded);
        return BinaryPrimitives.ReadUInt64LittleEndian(padded);
    }

    private static string Float(byte[] bytes)
    {
        float value = BinaryPrimitives.ReadSingleLittleEndian(bytes);
        if (float.IsNaN(value)) return "nan";
        if (float.IsInfinity(value)) return value > 0 ? "inf" : "-inf";

        string shortest = Decimal(value);
        return shortest.AsSpan().ContainsAny('.', 'E') ? shortest : $"{shortest}.0";
    }

    private static string Decimal<T>(T value) where T : INumber<T> => value.ToString(null, CultureInfo.InvariantCulture);

    private static string Hexadecimal(byte[] value) => $"0x{Hex(Number(value), value.Length * 2)}";

    private static string Hex<T>(T value, int digits) where T : IBinaryInteger<T> => value.ToString($"X{digits}", CultureInfo.InvariantCulture);
}
