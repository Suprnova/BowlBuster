using EvilHop.Assets;
using static BowlBuster.Platforms.ValueKind;

namespace BowlBuster.Platforms;

/// <summary>
/// A named field of a structure the game builds at run time, or of an asset.
/// </summary>
/// <param name="Name">The field's name, as rules claim it.</param>
/// <param name="Offset">The field's offset in the object.</param>
/// <param name="Size">The field's size in bytes.</param>
/// <param name="Kind">How the game reads the field's bytes, from the code that reads it. A field larger than one value of its kind is an array of them.</param>
public sealed record LiveField(string Name, uint Offset, uint Size, ValueKind Kind)
{
    /// <summary>
    /// The enum that names the values of an <see cref="ValueKind.Enum"/> field or the bits of a
    /// <see cref="ValueKind.Flags"/> field, or <see langword="null"/> when nothing names them.
    /// </summary>
    public Type? Values { get; init; }

    /// <summary>The first offset past the field.</summary>
    public uint End => Offset + Size;
}

/// <summary>
/// Looks fields up by offset.
/// </summary>
public static class LiveFields
{
    /// <summary>
    /// Finds the field that covers an offset.
    /// </summary>
    /// <param name="fields">The fields of a structure.</param>
    /// <param name="offset">The offset in the structure.</param>
    /// <returns>The field, or <see langword="null"/> when none covers the offset.</returns>
    public static LiveField? FieldAt(this IReadOnlyList<LiveField> fields, uint offset) =>
        fields.FirstOrDefault(field => offset >= field.Offset && offset < field.End);
}

/// <summary>
/// A family of live types that share the start of their layout, such as every entity. A family has no objects of its
/// own; it is what a rule names to claim a field for every type in it.
/// </summary>
/// <param name="Name">The family's name, as rules name it.</param>
/// <param name="Parent">The wider family this one belongs to, or <see langword="null"/> for <see cref="Base"/>.</param>
public sealed record LiveFamily(string Name, LiveFamily? Parent)
{
    /// <summary>Every live object: the header the event dispatch, links and lookups read.</summary>
    public static LiveFamily Base { get; } = new(nameof(Base), null);

    /// <summary>The entities: objects with a model, a bound and the per-frame entity callbacks.</summary>
    public static LiveFamily Entity { get; } = new(nameof(Entity), Base);

    /// <summary>The menu and HUD elements, with their motion and custom logic.</summary>
    public static LiveFamily UI { get; } = new(nameof(UI), Base);

    /// <summary>
    /// The family's names from <see cref="Base"/> down to this one.
    /// </summary>
    public IEnumerable<string> Chain => Parent is null ? [Name] : [.. Parent.Chain, Name];
}

/// <summary>
/// A live object type: what the scene allocates one array of per type.
/// </summary>
/// <param name="Id">The type byte every object of the type holds at <c>+8</c>.</param>
/// <param name="Name">The type's name in the executable's type tables.</param>
/// <param name="Size">The size of one object, or 0 for a type whose objects vary in size, each a block of its own.</param>
/// <param name="Fields">The fields the layout names, in offset order. Bytes no field covers are unnamed.</param>
public sealed record LiveType(byte Id, string Name, uint Size, IReadOnlyList<LiveField> Fields)
{
    /// <summary>
    /// The family the type belongs to: <see cref="LiveFamily.Base"/> unless its layout extends a narrower one's.
    /// </summary>
    public LiveFamily Family { get; init; } = LiveFamily.Base;

    /// <summary>
    /// How many bits of its scene's saved state a persistent object of the type takes: 0 for a type the save skips, or
    /// <see langword="null"/> when the width isn't known.
    /// </summary>
    public uint? SavedBits { get; init; } = 0;

    /// <summary>
    /// The names a rule may claim the type's fields under, most general first: its family's chain, then its own name,
    /// as <c>Base</c>, <c>Entity</c>, <c>PLAT</c>.
    /// </summary>
    public IReadOnlyList<string> Chain => [.. Family.Chain, Name];

    /// <summary>
    /// Finds the field that covers an offset.
    /// </summary>
    /// <param name="offset">The offset in the object.</param>
    /// <returns>The field, or <see langword="null"/> when the layout names none there.</returns>
    public LiveField? FieldAt(uint offset) => Fields.FieldAt(offset);
}

/// <summary>
/// The layout of a fixed-size record the game builds at run time.
/// </summary>
/// <param name="Size">The record's size.</param>
/// <param name="Fields">The fields the layout names, in offset order.</param>
public sealed record RecordLayout(uint Size, IReadOnlyList<LiveField> Fields)
{
    /// <summary>
    /// Finds the field that covers an offset.
    /// </summary>
    /// <param name="offset">The offset in the record.</param>
    /// <returns>The field, or <see langword="null"/> when the layout names none there.</returns>
    public LiveField? FieldAt(uint offset) => Fields.FieldAt(offset);
}

/// <summary>
/// A site that allocates an array of live objects.
/// </summary>
/// <param name="Caller">The allocation's return address.</param>
/// <param name="Type">The type the site always allocates, so no object's type byte is read: for an array the game leaves empty, or a site of one object. <see langword="null"/> reads the type from the first object.</param>
/// <param name="ObjectSize">The size of the site's objects when it isn't their type's, for a site whose object extends its type's layout. <see langword="null"/> takes the type's size.</param>
/// <param name="Only">The types a site that allocates other things too may hold; a block of any other type has no name. <see langword="null"/> allows every type.</param>
public sealed record LiveArraySite(uint Caller, byte? Type = null, uint? ObjectSize = null, IReadOnlyList<byte>? Only = null);

/// <summary>
/// The live object types, the sites that allocate their arrays, and where their objects' assets are.
/// </summary>
/// <param name="Types">Every type, static and dynamic.</param>
/// <param name="Sites">The sites of the live object arrays.</param>
/// <param name="BootArchives">The archives the game loads once at boot, below every scene, named as a recording names an archive. A scene's objects whose assets aren't in its own archives have them here.</param>
/// <param name="DirectoryRecord">A record of an archive's asset directory: one per asset, in ascending ID order.</param>
public sealed record LiveLayouts(IReadOnlyList<LiveType> Types, IReadOnlyList<LiveArraySite> Sites, IReadOnlyList<string> BootArchives, RecordLayout DirectoryRecord)
{
    private readonly Dictionary<byte, LiveType> byId = Types.ToDictionary(static type => type.Id);

    /// <summary>
    /// Finds a type by its type byte.
    /// </summary>
    /// <param name="id">The type byte.</param>
    /// <returns>The type, or <see langword="null"/> when no table has it.</returns>
    public LiveType? Find(byte id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// The Xbox layouts: the static type table at <c>0x2B6AA0</c>, the dynamic kinds ending at <c>0x29784C</c>,
    /// the fields the executable confirms, and the array sites: the scene's own five, the MovePoints', the surfaces' and
    /// the dispatchers', the player entity (a <c>PLYR</c> of <c>0x2B8</c> bytes), and the NPCs, which <c>operator new</c>
    /// allocates among other classes. The widths of the saved states are read from the handlers <c>zSceneLoad</c>
    /// dispatches to (<c>0x69E18</c>, indexed by <c>0x69E8C</c>).
    /// </summary>
    public static LiveLayouts Xbox { get; } = BuildXbox();

    private static LiveLayouts BuildXbox()
    {
        LiveField[] header =
        [
            new("vtable", 0x0, 4, Address),
            new("id", 0x4, 4, AssetId),
            new("baseType", 0x8, 1, BaseType),
            new("linkCount", 0x9, 1, U8),
            new("baseFlags", 0xA, 2, Flags) { Values = typeof(LiveBaseBits) },
            new("links", 0xC, 4, Address),
            new("eventHandler", 0x10, 4, Address),
        ];
        LiveField[] @base = [.. header, new("asset", 0x14, 4, Address)];
        LiveField[] entity =
        [
            .. @base,
            new("flags", 0x1A, 1, Flags),
            new("pflags", 0x1D, 1, Flags),
            new("moreFlags", 0x1E, 2, Flags),
            new("visUpdate", 0x28, 4, Address),
            new("model", 0x2C, 4, Address),
            new("collModel", 0x30, 4, Address),
            new("camcollModel", 0x34, 4, Address),
            new("update", 0x38, 4, Address),
            new("endUpdate", 0x3C, 4, Address),
            new("bupdate", 0x40, 4, Address),
            new("move", 0x44, 4, Address),
            new("render", 0x48, 4, Address),
            new("frame", 0x4C, 4, Address),
            new("collis", 0x50, 4, Address),
            new("gridb", 0x54, 0xC, Bytes),
            new("gridb.grid", 0x60, 4, Address),
            new("gridb.head", 0x64, 4, Address),
            new("gridb.next", 0x68, 4, Address),
            new("bound.type", 0x8C, 1, U8),
            new("bound.mat", 0xB4, 4, Address),
            new("transl", 0xB8, 4, Address),
            new("ffx", 0xBC, 4, Address),
            new("driver", 0xC0, 4, Address),
            new("driven", 0xC4, 4, Address),
            new("simpShadow", 0xCC, 4, Address),
            new("atbl", 0xDC, 4, Address),
        ];
        LiveField[] ui = [.. @base, new("selectedMotion", 0x4C, 4, Address), new("unselectedMotion", 0x50, 4, Address), new("custom", 0x54, 4, Address), new("motion", 0x60, 4, Address), new("motionTime", 0x64, 4, Bytes)];

        LiveType[] types =
        [
            new(0x01, "TRIG", 0x1C0, [.. entity, new("box", 0xE0, 0x18, F32)]) { Family = LiveFamily.Entity },
            new(0x03, "PLYR", 0xE0, entity) { Family = LiveFamily.Entity },
            new(0x04, "PKUP", 0x2B0, [.. entity, new("state", 0x2A4, 4, U32), new("pickupFlags", 0x2AC, 4, Flags)]) { Family = LiveFamily.Entity },
            new(0x05, "ENV", 0x18, @base),
            new(0x06, "PLAT", 0x2C0, Sorted(
            [
                .. entity,
                new("platform.type", 0x1C, 1, ValueKind.Enum) { Values = typeof(PlatformType) },
                new("motion.asset", 0xF0, 4, Address),
                new("motion.kind", 0xF4, 1, U8),
                new("mech.rotptr", 0x1AC, 4, Address),
                new("drv.otm", 0x1E4, 4, F32),
                new("drv.otmr", 0x1E8, 4, F32),
                new("drv.os", 0x1EC, 4, F32),
                new("drv.tm", 0x1F0, 4, F32),
                new("drv.tmr", 0x1F4, 4, F32),
                new("drv.s", 0x1F8, 4, F32),
                new("drv.odriver", 0x1FC, 4, Address),
                new("drv.driver", 0x200, 4, Address),
                new("destructible", 0x2A4, 4, Address),
            ])) { Family = LiveFamily.Entity },
            new(0x07, "CAM", 0x18, @base),
            new(0x0B, "SIMP", 0x104, [.. entity, new("sasset", 0xE0, 4, Address), new("sflags", 0xE4, 4, Flags), new("destructible", 0xF4, 4, Address), new("smgr", 0xF8, 4, Address)]) { Family = LiveFamily.Entity },
            new(0x0D, "MVPT", 0x34, @base),
            new(0x0E, "TIMR", 0x20, @base),
            new(0x10, "PORT", 0x18, @base),
            new(0x11, "GRUP", 0x24, [.. @base, new("items", 0x18, 4, Address), new("last_index", 0x1C, 4, Bytes), new("flg_group", 0x20, 4, Flags)]),
            new(0x12, "PEND", 0x1C0, @base),
            new(0x16, "CNTR", 0x1C, [.. @base, new("count", 0x18, 2, S16), new("state", 0x1A, 1, U8)]),
            new(0x17, "HANG", 0x134, @base),
            new(0x18, "BUTN", 0x1F0, @base),
            new(0x1A, "SURF", 0x2C, @base),
            new(0x1C, "hud:image", 0xC4, ui) { Family = LiveFamily.UI },
            new(0x1D, "VOLU", 0x18, @base),
            new(0x1E, "DPAT", 0x1C, @base),
            new(0x1F, "COND", 0x1C, @base),
            new(0x24, "FOG", 0x18, @base),
            new(0x25, "LITE", 0x68, @base),
            new(0x26, "PARE", 0x94, @base),
            new(0x27, "PARS", 0x30, @base),
            new(0x28, "CSNM", 0x28, @base),
            new(0x29, "EGEN", 0x120, @base),
            new(0x2A, "SCRP", 0x28, [.. @base, new("nextEvent", 0x18, 4, Address), new("running", 0x1C, 4, Bytes), new("clock", 0x20, 4, F32), new("speed", 0x24, 4, F32)]),
            new(0x2B, "NPC", 0, header),
            new(0x2F, "BOUL", 0x20C, @base),
            new(0x31, "Teleport", 0x14C, @base),
            new(0x32, "BusStop", 0x34, @base),
            new(0x33, "text_box", 0xE0,
            [
                .. header,
                new("flags", 0x14, 1, Flags),
                new("padding", 0x15, 3, Bytes),
                new("asset", 0x18, 4, Address),
                new("tb.context", 0x74, 4, Address),
                new("next", 0xD4, 4, Address),
                new("prev", 0xD8, 4, Address),
                new("bgtex", 0xDC, 4, Address),
            ]),
            new(0x34, "talk_box", 0x44, @base),
            new(0x35, "task_box", 0x2C,
            [
                .. header,
                new("active", 0x14, 4, Bytes),
                new("asset", 0x1C, 4, Address),
                new("state", 0x20, 4, U32),
                new("talkBox", 0x24, 4, Address),
                new("current", 0x28, 4, Address),
            ]),
            new(0x36, "BoulderGenerator", 0x5C, @base),
            new(0x38, "DSCO", 0x68, @base),
            new(0x3A, "hud:model", 0xAC, ui) { Family = LiveFamily.UI },
            new(0x3B, "hud:meter:font", 0x164, ui) { Family = LiveFamily.UI },
            new(0x3C, "hud:meter:unit", 0x1A0, ui) { Family = LiveFamily.UI },
            new(0x3D, "bungee_hook", 0x1C, @base),
            new(0x3E, "Flythrough", 0x18, @base),
            new(0x3F, "TRCK", 0x104, @base),
            new(0x45, "Camera_Tweak", 0x18, @base),
            new(0x47, "hud:text", 0x190, ui) { Family = LiveFamily.UI },
            new(0x48, "logic:reference", 0x18, @base),
            new(0x4B, "SDFX", 0x20, @base),
            new(0x4E, "flame_emitter", 0x80, @base),
            new(0x50, "ui:text", 0x74, ui) { Family = LiveFamily.UI },
            new(0x51, "ui:image", 0x94, ui) { Family = LiveFamily.UI },
            new(0x52, "ui:model", 0x78, ui) { Family = LiveFamily.UI },
            new(0x57, "ui:box", 0x100, ui) { Family = LiveFamily.UI },
            new(0x5A, "ui:text:user string", 0x80, ui) { Family = LiveFamily.UI },
            new(0x5B, "Rumble", 0x18, @base),
            new(0x5C, "Rumble Spherical Emitter", 0x20, @base),
            new(0x5D, "Rumble Box Emitter", 0x1C, @base),
            new(0x61, "ui:list", 0x80, ui) { Family = LiveFamily.UI },
            new(0x65, "Lightning", 0x1C, @base),
            new(0x69, "smoke_emitter", 0xA0, @base),
            new(0x6A, "VentType", 0x24, @base),
            new(0x6B, "Vent", 0x270, @base),
            new(0x6D, "RaceTimer", 0x40, @base),
            new(0x6E, "ScreenFade", 0x2C, @base),
            new(0x71, "RingControl", 0x384, [.. @base, new("ringCount", 0x24, 4, U32), new("activeRing", 0x28, 4, Bytes), new("rings", 0x30, 200 * 4, Bytes)]),
            new(0x72, "Ring", 0xB0, @base),
            new(0x74, "water_body", 0x34, @base),
            new(0x78, "spotlight", 0xE0, @base),
            new(0x7B, "ui:controller", 0x6C, ui) { Family = LiveFamily.UI },
            new(0x7D, "JSP Extra Data", 0x14, header),
            new(0x86, "Function Generator", 0x30, @base),
        ];

        Dictionary<byte, uint?> savedBits = new (uint? Bits, byte[] Types)[]
        {
            (1, [0x05, 0x07, 0x0D, 0x10, 0x11, 0x1A, 0x1E, 0x1F, 0x24, 0x25, 0x2A, 0x3E, 0x45]),
            (2, [0x01, 0x06, 0x0B, 0x12, 0x17]),
            (8, [0x35]),
            (11, [0x04]),
            (25, [0x16]),
            (32, [0x6D]),
            (41, [0x0E]),
            (null, [0x18, 0x1D, 0x29, 0x31]),
        }.SelectMany(static width => width.Types.Select(type => (type, width.Bits))).ToDictionary();

        return new LiveLayouts([.. types.Select(type => type with { SavedBits = savedBits.GetValueOrDefault(type.Id, 0u) })], [new(0x68E71), new(0x68F3B), new(0x68D28), new(0x69081, 0x03), new(0x6913B), new(0x4577C), new(0x1A05D5), new(0x72670, 0x03, 0x2B8), new(0x33273), new(0x18A15A, Only: [0x2B])],
            ["boot", @"MN\mnuc"],
            new RecordLayout(0x60,
            [
                new("id", 0x0, 4, AssetId),
                new("type", 0x4, 4, Bytes),
                new("data", 0x24, 4, Address),
                new("typeInfo", 0x34, 4, Address),
                new("package", 0x3C, 4, Address),
                new("name", 0x40, 0x20, Bytes),
            ]));
    }

    private static LiveField[] Sorted(LiveField[] fields) => [.. fields.OrderBy(static field => field.Offset)];
}
