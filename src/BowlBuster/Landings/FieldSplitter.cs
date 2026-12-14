using BowlBuster.Platforms;

namespace BowlBuster.Landings;

/// <summary>
/// Splits the written words of a landing into the fields they land on.
/// </summary>
/// <remarks>
/// A byte in a named field joins the field, wherever in the footprint the byte comes from, so a field under two words
/// is one field. Bytes no layout names join the bytes just before them when both are of the same element, and bytes
/// outside every live block when both are in the same kind of memory by the same block; each such run is a field of its
/// own.
/// </remarks>
internal static class FieldSplitter
{
    /// <summary>
    /// Splits written words into fields.
    /// </summary>
    /// <param name="sphere">The stale pointer the words are written through.</param>
    /// <param name="words">The footprint's words. Those the write doesn't store are left out.</param>
    /// <param name="at">What lies at an address, and its name.</param>
    /// <returns>The fields, in address order.</returns>
    public static IReadOnlyList<LandingField> Split(uint sphere, IEnumerable<FootprintWord> words, Func<uint, (LandingRegion Region, RegionName? Name)> at)
    {
        List<Piece> pieces = [];
        Piece? previous = null;

        foreach (FootprintWord word in words.Where(static word => word.Written is not null))
        {
            uint start = sphere + word.Offset;

            for (uint offset = 0; offset < word.Size;)
            {
                uint address = start + offset;
                (LandingRegion region, RegionName? name) = at(address);
                uint length = 1;

                if (name?.InField is { } position)
                {
                    uint fieldStart = address - position.Offset;
                    length = Math.Min((uint)word.Size - offset, position.Field.Size - position.Offset);
                    previous = pieces.Find(piece => piece.IsField && piece.Address == fieldStart && piece.Name == name.Piece)
                        ?? Add(pieces, new Piece(fieldStart, region with { Offset = region.Offset - position.Offset }, name.Piece, true) { Size = position.Field.Size });
                }
                else if (previous is not { IsField: false } || previous.End != address || !previous.Continues(region, name))
                {
                    previous = Add(pieces, new Piece(address, region, name, false));
                }

                previous.Take(word, offset, address, length);
                offset += length;
            }
        }

        return [.. pieces.OrderBy(static piece => piece.Address).Select(static piece => piece.ToField())];
    }

    private static Piece Add(List<Piece> pieces, Piece piece)
    {
        pieces.Add(piece);
        return piece;
    }

    private sealed class Piece(uint address, LandingRegion region, RegionName? name, bool isField)
    {
        private readonly List<FieldWrite> writes = [];

        public uint Address => address;

        public RegionName? Name => name;

        public bool IsField => isField;

        public uint Size { get; set; }

        public uint End => Address + Size;

        public bool Continues(LandingRegion next, RegionName? nextName) => next.Kind == region.Kind && next.Block == region.Block
            && (name is null ? nextName is null : nextName is not null && nextName.Piece == name.Piece);

        public void Take(FootprintWord word, uint wordOffset, uint at, uint length)
        {
            if (!isField) Size += length;

            uint fieldOffset = at - Address;
            int last = writes.Count - 1;

            if (last >= 0 && writes[last] is var before && before.Word == word && before.WordOffset + before.Length == wordOffset)
                writes[last] = before with { Length = before.Length + length };
            else
                writes.Add(new FieldWrite(word, wordOffset, fieldOffset, length));
        }

        public LandingField ToField() => new(Address, Size, region, name, [.. writes.OrderBy(static write => write.FieldOffset)]);
    }
}
