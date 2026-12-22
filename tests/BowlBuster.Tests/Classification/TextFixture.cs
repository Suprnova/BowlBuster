using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Tests.Landings;
using BowlBuster.Tests.Recordings;

namespace BowlBuster.Tests.Classification;

/// <summary>
/// An invented load with two live blocks: a platform array the fields under test lie in, and one no namer names.
/// </summary>
internal static class TextFixture
{
    public const uint PlatAddress = 0x900000;
    public const uint PlatRecorded = 0x500000;
    public const uint OtherAddress = 0x910000;
    public const uint OtherRecorded = 0x510000;
    public const uint OtherCaller = 0x123456;
    public const uint CrateId = 0x1234;
    public const uint NamelessId = 0x5678;

    public static readonly PlatformProfile Profile = PlatformProfile.XboxNtscU;
    public static readonly LiveType Plat = Profile.Live.Find(0x06)!;
    public static readonly AssetRef Crate = new(CrateId, "CRATE", typeof(object));
    public static readonly FieldOwner Lift = new("live", ["Base", "Entity", "PLAT", "PLAT/Mechanism"], "LIFT", 3, 0x9ABC);

    private static readonly PlacedBlock Plats = Block(PlatAddress, PlatRecorded, Profile.Live.Sites[0].Caller);

    public static LandingMemory Memory(bool hasDisc = true)
    {
        LiveObjectNamerTests.AssetLayers? layers = hasDisc
            ? new(new() { [("TEST", CrateId)] = Crate, [("TEST", NamelessId)] = new AssetRef(NamelessId, "", typeof(object)) })
            : null;
        return new(new OriginalBytesReader(Profile, layers), new RegionNamer(Profile, layers), [Plats, Block(OtherAddress, OtherRecorded, OtherCaller)], [new LoadContext(new FakeCapture(0x800000), ["TEST"])]);
    }

    public static Landing Landing(uint sphere = PlatAddress, bool hasDisc = true) =>
        new(new SphereAssignment(0, sphere), null, new LandingHeap(0x920000, 0x920000, 0), [], [], Memory(hasDisc));

    public static LandingField Field(RegionName? name, uint size = 4, RegionKind kind = RegionKind.Block, params FieldWrite[] writes) =>
        new(PlatAddress + 0x100, size, new LandingRegion(kind, Plats, 0x100), name, writes);

    /// <summary>A field of a kind, in a structure that has nothing else to print.</summary>
    public static LandingField Field(ValueKind kind, uint size, Type? values = null, params FieldWrite[] writes) =>
        Field(new SceneName(0x10, new LiveField("field", 0x10, size, kind) { Values = values }), size, writes: writes);

    public static FieldClassification Classified(LandingField field, FieldTarget target, byte[]? value = null, byte[]? original = null) =>
        new(field, target, CatalogNames.WrittenFloat, CatalogNames.WriteWhole)
        {
            Value = value is null ? FieldBytes.Missing(Unavailable.NoOriginalBytes) : new FieldBytes(value, null),
            Original = original is null ? FieldBytes.Missing(Unavailable.NoOriginalBytes) : new FieldBytes(original, null) { Source = ByteSource.Capture },
        };

    public static FieldClassification OnLift(string field, byte[]? value = null, byte[]? original = null)
    {
        LiveField named = Plat.Fields.Single(candidate => candidate.Name == field);
        return Classified(Field(new LiveObjectName(Plat, 3, 0x9ABC, null, named.Offset, named), named.Size), new RuleTarget(Lift, field), value, original);
    }

    public static byte[] Bytes(params IEnumerable<uint> words) => [.. words.SelectMany(BitConverter.GetBytes)];

    private static PlacedBlock Block(uint address, uint recorded, uint caller) =>
        new(0, 0, address - 0xC, address, 0x1000, new AllocRequest(0x1000, 16, recorded, caller));
}
