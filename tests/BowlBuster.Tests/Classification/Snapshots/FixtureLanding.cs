using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Tests.Classification.Snapshots;

/// <summary>
/// Resolves a landing from its blocks, as a simulation does.
/// </summary>
internal static class FixtureLanding
{
    /// <param name="outside">What lies at an address no live block holds.</param>
    public static Landing Build(
        PlatformProfile profile, ILayerSource layers, SphereAssignment sphere, LandingHeap heap, IReadOnlyList<PlacedBlock> live, IReadOnlyList<LoadContext> loads,
        Func<uint, LandingRegion> outside)
    {
        OriginalBytesReader originals = new(profile, layers);
        RegionNamer namer = new(profile, layers);
        LandingMemory memory = new(originals, namer, live, loads);

        LandingRegion Region(uint address) => memory.BlockAt(address) is { } block ? new(RegionKind.Block, block, address - block.Address) : outside(address);
        LoadContext? Load(LandingRegion region) => region.Block is { } block ? loads[block.Position] : null;
        LandingWord Word(FootprintWord word)
        {
            uint address = sphere.Address + word.Offset;
            LandingRegion region = Region(address);
            (OriginalBytes? original, bool isVolatile) = originals.Read(region, word, Load(region)?.Capture);
            return new(word, address, region, original, isVolatile, namer.Name(region, Load(region), live));
        }

        return new(
            sphere,
            null,
            heap,
            [.. profile.Footprint.Words.Select(Word)],
            FieldSplitter.Split(sphere.Address, profile.Footprint.Words, address => (Region(address), namer.Name(Region(address), Load(Region(address)), live))),
            memory);
    }
}
