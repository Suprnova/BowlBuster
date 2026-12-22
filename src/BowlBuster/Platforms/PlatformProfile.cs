using static BowlBuster.Platforms.ValueKind;

namespace BowlBuster.Platforms;

/// <summary>
/// The addresses and constants of one platform's build of the game.
/// </summary>
/// <param name="Heap0">The heap that holds everything a landing can reach.</param>
/// <param name="PlayerEntitySize">The size in bytes of the player entity that every scene load allocates and never frees.</param>
/// <param name="Pools">The constants of the model pools.</param>
/// <param name="Sites">The allocation sites the simulator tells apart.</param>
/// <param name="LayerRounding">The multiple a class-1 archive layer's block is rounded up to from its image's length.</param>
/// <param name="Platform">The platform's name in a recording. A recording made on another platform can't be replayed on this profile.</param>
/// <param name="Footprint">What the stale write touches.</param>
/// <param name="Live">The live object types and the sites of their arrays.</param>
/// <param name="Scene">The scene's own structures beyond its live objects.</param>
/// <param name="Image">Where the executable lies in memory.</param>
/// <param name="Memory">Which memory is mapped while the game runs.</param>
public sealed record PlatformProfile(
    HeapProfile Heap0,
    uint PlayerEntitySize,
    ModelPoolProfile Pools,
    AllocationSites Sites,
    uint LayerRounding,
    string Platform,
    FootprintProfile Footprint,
    LiveLayouts Live,
    SceneStructures Scene,
    ExecutableImage Image,
    MemoryMap Memory)
{
    /// <summary>
    /// The objects every reset finds by name, one name per number from 1.
    /// </summary>
    public required NumberedNames ResetNames { get; init; }

    private const uint ScaleWord = 0x40833333;

    /// <summary>
    /// The Xbox NTSC-U retail build, which the Xbox UK build shares.
    /// </summary>
    public static PlatformProfile XboxNtscU { get; } = new(
        new HeapProfile(0xE00000, 12, 16, 12),
        0x2B8,
        new ModelPoolProfile(
            [new(0x31, 0x40), new(0x4A, 8), new(0x144, 1)],
            0xC,
            0xA0,
            0x40,
            0x40,
            [new("next", 0x0, 4, Address), new("matrices", 0x4, 4, U32), new("freeList", 0x8, 4, Address)],
            [
                new("next", 0x0, 4, Address),
                new("pool", 0x8, 4, Address),
                new("anim", 0xC, 4, Address),
                new("data", 0x10, 4, Address),
                new("pipeFlags", 0x14, 4, Flags),
                new("colour", 0x20, 0xC, Vector3),
                new("alpha", 0x2C, 4, F32),
                new("fadeNear", 0x30, 4, F32),
                new("fadeFar", 0x34, 4, F32),
                new("surf", 0x38, 4, Address),
                new("bucket", 0x3C, 4, Address),
                new("bucketNext", 0x40, 4, Address),
                new("flags", 0x4C, 2, Flags),
                new("boneCount", 0x4E, 1, U8),
                new("mat", 0x54, 4, Address),
                new("scale", 0x58, 0xC, Vector3),
                new("box", 0x64, 0x18, F32),
            ]),
        new AllocationSites(0x72670, 0x182B2A, 0xAF43D, 0x192860, 0x186603, 0x74031),
        0x800,
        "xbox",
        new FootprintProfile(
        [
            new(0x38, 4, 0),
            new(0x58, 4, ScaleWord),
            new(0x5C, 4, ScaleWord),
            new(0x60, 4, ScaleWord),
            new(0x10, 4, null),
            new(0x14, 4, null),
            new(0x2C, 4, null),
            new(0x30, 4, null),
            new(0x34, 4, null),
            new(0x3C, 4, null),
            new(0x4C, 2, null),
            new(0x4E, 1, null),
            new(0x54, 4, null),
            new(0x64, 4, null),
            new(0x68, 4, null),
            new(0x6C, 4, null),
            new(0x70, 4, null),
            new(0x74, 4, null),
            new(0x78, 4, null),
        ]),
        LiveLayouts.Xbox,
        SceneStructures.Xbox,
        new ExecutableImage(0x11000, 0x28CAA0, 0x4869D8),
        new MemoryMap(
        [
            new(0x00010000, 0x00011000, MemoryAccess.Writable),
            new(0x00011000, 0x0021A000, MemoryAccess.ReadOnly),
            new(0x0021A000, 0x00272000, MemoryAccess.Writable),
            new(0x00272000, 0x00280000, MemoryAccess.ReadOnly),
            new(0x00285000, 0x00286000, MemoryAccess.ReadOnly),
            new(0x00286000, 0x0028D000, MemoryAccess.Writable),
            new(0x0028D000, 0x002AF000, MemoryAccess.ReadOnly),
            new(0x002AF000, 0x00487000, MemoryAccess.Writable),
            new(0x00487000, 0x0048D000, MemoryAccess.ReadOnly),
            new(0x0048D000, 0x0049C000, MemoryAccess.Writable),
            new(0x004AC000, 0x004B3000, MemoryAccess.ReadOnly),
            new(0x004C0000, 0x005C0000, MemoryAccess.Varies),
            new(0x005C0000, 0x013C1000, MemoryAccess.Writable),
            new(0x013D0000, 0x04000000, MemoryAccess.Varies),
            new(0x80000000, 0x84000000, MemoryAccess.Varies),
            new(0xC0000000, 0xE0000000, MemoryAccess.Varies),
            new(0xF0000000, 0xFFC00000, MemoryAccess.Writable),
        ]))
    {
        ResetNames = new("ENEMY_MANLINESS_POINT{0:D2}", 100),
    };
}
