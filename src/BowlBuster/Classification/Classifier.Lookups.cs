using BowlBuster.Catalog;
using BowlBuster.Landings;
using System.Buffers.Binary;

namespace BowlBuster.Classification;

public sealed partial class Classifier
{
    private const uint SlotSize = LookupTableNamer.SlotSize;

    private static readonly FieldKey LookupEntry = new("lookup", "lookup", CatalogNames.Entry);

    private FieldClassification Lookup(FieldClassification result, FieldContext context, LookupEntryName entry, IReadOnlyList<FieldContext> lookups)
    {
        PlacedBlock table = context.Field.Region.Block!.Value;
        LandingMemory memory = context.Landing.Memory;
        FieldContext[] slot = [.. lookups.Where(other => other.Field.Region.Block == table && ((LookupTarget)other.Target).Entry.Slot == entry.Slot)];

        if (Entry(memory, table, entry.Slot) is not { } original) return Unknown(result, EngineVerdict.Lookup, Unavailable.NoOriginalBytes.ReasonName(), LookupEntry);
        if (original.Id is 0) return result with { Verdict = EngineVerdict.EmptySlot, Effects = [Effect.None] };
        if (entry.IsPointer && slot.Any(static other => !((LookupTarget)other.Target).Entry.IsPointer))
            return result with { Verdict = EngineVerdict.Lookup, Effects = [Effect.None] };

        (uint id, uint pointer) = Written(original, table.Address + ((uint)entry.Slot * SlotSize), slot);
        IEnumerable<(SlotEntry Entry, string Field)> affected = entry.IsPointer
            ? [(original, pointer is 0 ? CatalogNames.LookupUnfindable : CatalogNames.LookupInvalid)]
            : [(original, CatalogNames.LookupUnfindable), .. id is 0 ? CutOff(memory, table, entry.Slot).Select(static cut => (cut, CatalogNames.LookupUnfindable)) : []];

        return result with { Verdict = EngineVerdict.Lookup, Affected = [.. affected.Select(lost => Affected(context, table.Position, lost.Entry, lost.Field))] };
    }

    private FieldClassification Affected(FieldContext context, int position, SlotEntry entry, string field)
    {
        LandingMemory memory = context.Landing.Memory;
        uint? address = memory.FromRecorded(entry.Pointer, position);
        FieldClassification result = new(context.Field, context.Target, context.Written, context.Write) { Value = context.Value, Original = context.Original };

        if (address is not { } objectAddress || memory.Name(objectAddress) is not LiveObjectName { OffsetInObject: 0 } live)
            return Unknown(result, EngineVerdict.Lookup, Unavailable.NoOriginalBytes.ReasonName(), LookupEntry);

        FieldTarget target = FieldTargets.Of(live, objectAddress, field, memory, catalog);
        result = result with { Target = target };

        return target switch
        {
            RuleTarget rule => ByRules(result, context with { Target = rule }, rule),
            UnreadDiscriminatorTarget unread => Unread(result, unread),
            _ => throw new InvalidOperationException($"A live object's field has no {target.GetType().Name}."),
        };
    }

    private static IEnumerable<SlotEntry> CutOff(LandingMemory memory, PlacedBlock table, int zeroed)
    {
        int count = (int)(table.Size / SlotSize);
        int Distance(int from, int to) => (to - from + count) % count;

        for (int step = 1; step < count; step++)
        {
            int slot = (zeroed + step) % count;
            if (Entry(memory, table, slot) is not { Id: not 0 } entry) yield break;

            int home = (int)(entry.Id % (uint)count);
            if (Distance(home, zeroed) < Distance(home, slot)) yield return entry;
        }
    }

    private static SlotEntry? Entry(LandingMemory memory, PlacedBlock table, int slot)
    {
        Span<byte> bytes = stackalloc byte[(int)SlotSize];
        return memory.Read(table.Address + ((uint)slot * SlotSize), bytes) is null
            ? null
            : new SlotEntry(slot, BinaryPrimitives.ReadUInt32LittleEndian(bytes), BinaryPrimitives.ReadUInt32LittleEndian(bytes[sizeof(uint)..]));
    }

    private static (uint Id, uint Pointer) Written(SlotEntry original, uint slotAddress, IEnumerable<FieldContext> slot)
    {
        byte[] bytes = new byte[SlotSize];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, original.Id);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(sizeof(uint)), original.Pointer);

        foreach (LandingField field in slot.Select(static context => context.Field))
            foreach (FieldWrite write in field.Writes)
                for (int index = 0; index < write.Bytes.Count; index++)
                {
                    uint address = field.Address + write.FieldOffset + (uint)index;
                    if (address - slotAddress < SlotSize) bytes[address - slotAddress] = write.Bytes[index];
                }

        return (BinaryPrimitives.ReadUInt32LittleEndian(bytes), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(sizeof(uint))));
    }

    private readonly record struct SlotEntry(int Slot, uint Id, uint Pointer);
}
