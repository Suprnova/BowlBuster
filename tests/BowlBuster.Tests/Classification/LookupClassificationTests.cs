using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Classification;

public class LookupClassificationTests
{
    private const uint TableAddress = 0x900000;
    private const uint TableRecorded = 0x500000;
    private const uint ObjectsAddress = 0x910000;
    private const uint ObjectsRecorded = 0x600000;
    private const uint ArraySite = 0x68E71;
    private const int Slots = 16;

    private static readonly PlatformProfile Platform = PlatformProfile.XboxNtscU;
    private static readonly LiveType Plat = Platform.Live.Find(0x06)!;
    private static readonly FootprintWord Zero = new(0x38, 4, 0);
    private static readonly FootprintWord Float = new(0x58, 4, 0x40833333);
    private static readonly PlacedBlock Table = new(0, 0, TableAddress - 0xC, TableAddress, Slots * 8, new AllocRequest(Slots * 8, 16, TableRecorded, Platform.Sites.LookupTable));
    private static readonly PlacedBlock Objects = new(0, 1, ObjectsAddress - 0xC, ObjectsAddress, 4 * Plat.Size, new AllocRequest(4 * Plat.Size, 16, ObjectsRecorded, ArraySite));
    private static readonly CatalogNames Names = new(Platform);
    private static readonly Vocabulary Vocabulary = ReadVocabulary();

    private static readonly RuleCatalog Catalog = RuleCatalog.Create(Vocabulary, Names, [.. Rules("lost", CatalogNames.LookupUnfindable), .. Rules("invalid", CatalogNames.LookupInvalid)], []);

    private static Vocabulary ReadVocabulary()
    {
        using StreamReader reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Catalog", "Catalogs", "valid", "vocabulary.yaml"));
        return Vocabulary.Read(reader);
    }

    private static IReadOnlyList<Rule> Rules(string id, string field) => Rule.ReadFile(new StringReader($$"""
        region: live
        type: Base
        rules:
          - id: live.base.{{id}}
            fields: [{{field}}]
            outcomes:
              - { id: any, unknown: untraced-reader, report: r }
        """), Names, Vocabulary, "rules.yaml");

    private static uint ObjectRecorded(int element) => ObjectsRecorded + ((uint)element * Plat.Size);

    private static Dictionary<uint, byte> Memory(params (int Slot, uint Id, uint Pointer)[] entries)
    {
        Dictionary<uint, byte> bytes = [];
        void Word(uint address, uint value)
        {
            for (int index = 0; index < 4; index++) bytes[address + (uint)index] = (byte)(value >> (8 * index));
        }

        for (int slot = 0; slot < Slots; slot++)
        {
            Word(TableRecorded + ((uint)slot * 8), 0);
            Word(TableRecorded + ((uint)slot * 8) + 4, 0);
        }

        foreach ((int slot, uint id, uint pointer) in entries)
        {
            Word(TableRecorded + ((uint)slot * 8), id);
            Word(TableRecorded + ((uint)slot * 8) + 4, pointer);
        }

        for (int element = 0; element < 4; element++)
        {
            Word(ObjectRecorded(element) + 4, 0x1000u + (uint)element);
            Word(ObjectRecorded(element) + 8, Plat.Id);
        }

        return bytes;
    }

    private static LandingField Word(int slot, bool pointer, FootprintWord word)
    {
        uint offset = ((uint)slot * 8) + (pointer ? 4u : 0);
        return new(TableAddress + offset, 4, new LandingRegion(RegionKind.Block, Table, offset), new LookupEntryName(slot, pointer, null, null), [new FieldWrite(word, 0, 0, 4)]);
    }

    private static IReadOnlyList<FieldClassification> Classify(Dictionary<uint, byte> recorded, params LandingField[] fields)
    {
        Landing landing = new(
            new SphereAssignment(0, TableAddress), null, new LandingHeap(0, 0, 0), [], fields,
            new LandingMemory(new OriginalBytesReader(Platform, null), new RegionNamer(Platform, null), [Table, Objects], [new LoadContext(new PresetCapture(recorded), [])]));

        return new Classifier(Catalog, Platform).Classify(landing, "TEST").Fields;
    }

    private static (int? Element, string Field) Lost(FieldClassification affected) =>
        (Assert.IsType<RuleTarget>(affected.Target).Owner.Element, ((RuleTarget)affected.Target).Field);

    private static Dictionary<uint, byte> ThreeEntries => Memory((3, 0x103, ObjectRecorded(0)), (4, 0x213, ObjectRecorded(1)), (5, 0x105, ObjectRecorded(2)));

    [Fact]
    public void Classify_AZeroedId_LosesItsObjectAndEveryLaterEntryThatProbesPastIt()
    {
        FieldClassification slot = Classify(ThreeEntries, Word(3, false, Zero)).Single();

        Assert.Equal(EngineVerdict.Lookup, slot.Verdict);
        Assert.Equal([(0, CatalogNames.LookupUnfindable), (1, CatalogNames.LookupUnfindable)], slot.Affected.Select(Lost));
    }

    [Fact]
    public void Classify_AnIdUnderAFloat_LosesOnlyItsObject() =>
        Assert.Equal([(0, CatalogNames.LookupUnfindable)], Classify(ThreeEntries, Word(3, false, Float)).Single().Affected.Select(Lost));

    [Fact]
    public void Classify_AZeroedPointer_LosesItsObject() =>
        Assert.Equal([(1, CatalogNames.LookupUnfindable)], Classify(ThreeEntries, Word(4, true, Zero)).Single().Affected.Select(Lost));

    [Fact]
    public void Classify_APointerUnderAFloatWithItsIdIntact_IsInvalid() =>
        Assert.Equal([(1, CatalogNames.LookupInvalid)], Classify(ThreeEntries, Word(4, true, Float)).Single().Affected.Select(Lost));

    [Fact]
    public void Classify_BothHalvesOfAnEntry_TakeOnlyTheIdsOutcome()
    {
        IReadOnlyList<FieldClassification> fields = Classify(ThreeEntries, Word(5, false, Float), Word(5, true, Zero));

        Assert.Equal([(2, CatalogNames.LookupUnfindable)], fields[0].Affected.Select(Lost));
        Assert.Empty(fields[1].Affected);
        Assert.Equal((EngineVerdict.Lookup, Effect.None), (fields[1].Verdict, Assert.Single(fields[1].Effects)));
    }

    [Fact]
    public void Classify_AZeroedIdAtTheTablesEnd_CutsOffEntriesThatWrapAround()
    {
        Dictionary<uint, byte> recorded = Memory((15, 0x10F, ObjectRecorded(0)), (0, 0x10E, ObjectRecorded(1)), (1, 0x101, ObjectRecorded(2)));

        FieldClassification slot = Classify(recorded, Word(15, false, Zero)).Single();

        Assert.Equal([0, 1], slot.Affected.Select(static affected => Lost(affected).Element));
    }

    [Fact]
    public void Classify_AnEmptySlot_ChangesNothing()
    {
        FieldClassification slot = Classify(ThreeEntries, Word(8, false, Float)).Single();

        Assert.Equal((EngineVerdict.EmptySlot, Effect.None), (slot.Verdict, Assert.Single(slot.Effects)));
        Assert.Empty(slot.Affected);
    }

    [Fact]
    public void Classify_AnAffectedObject_IsClassifiedByItsRuleWithTheSlotsWrite()
    {
        FieldClassification lost = Classify(ThreeEntries, Word(4, true, Float)).Single().Affected.Single();

        Assert.Equal(("live.base.invalid", "4.1f", "whole"), (lost.Rule?.Id, lost.Written, lost.Write));
        Assert.Equal(["Base", "Entity", "PLAT"], Assert.IsType<RuleTarget>(lost.Target).Owner.Chain);
    }

    [Fact]
    public void Classify_APointerNoLiveObjectHeld_IsNoOriginalBytes()
    {
        Dictionary<uint, byte> recorded = Memory((3, 0x103, 0x700000));

        FieldClassification lost = Classify(recorded, Word(3, false, Float)).Single().Affected.Single();

        Assert.Equal(new UnknownResult("no-original-bytes", new FieldKey("lookup", "lookup", CatalogNames.Entry)), lost.Unknown);
    }

    [Fact]
    public void Classify_ASlotWithNoCapture_IsNoOriginalBytes() =>
        Assert.Equal("no-original-bytes", Classify([], Word(3, false, Float)).Single().Unknown?.Reason);
}
