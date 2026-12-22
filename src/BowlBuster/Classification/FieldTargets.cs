using BowlBuster.Catalog;
using BowlBuster.Landings;
using EvilHop.Assets;
using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BowlBuster.Classification;

/// <summary>
/// Finds what each field a landing touches is to the classifier.
/// </summary>
/// <remarks>
/// An object's chain runs through its subtypes as far as its original discriminators can be read: the game built the
/// object with them, so a write to a discriminator is that field's rule's to classify.
/// </remarks>
internal static partial class FieldTargets
{
    private const string Live = "live";

    /// <summary>
    /// Finds a touched field's target.
    /// </summary>
    /// <param name="field">The field.</param>
    /// <param name="memory">The landing's memory, which the object's discriminators are read from.</param>
    /// <param name="catalog">The catalog, whose discriminators and claims decide the chain.</param>
    /// <returns>The target.</returns>
    public static FieldTarget Of(LandingField field, LandingMemory memory, RuleCatalog catalog) => field.Region switch
    {
        { Kind: RegionKind.Padding } => new VerdictTarget(EngineVerdict.Padding),
        { Kind: RegionKind.Freed } => new VerdictTarget(EngineVerdict.Freed),
        { Kind: RegionKind.AboveHeap } => new VerdictTarget(EngineVerdict.AboveHeap),
        { Kind: RegionKind.Header, Block: { } block } => new UnknownRegionTarget(block.Request.Caller),
        _ when IsVolatile(field, memory) => new VerdictTarget(EngineVerdict.Volatile),
        { Block: { } block } => Named(field, block, memory, catalog),
        _ => throw new ArgumentException($"A {field.Region.Kind} region has no block.", nameof(field)),
    };

    private static bool IsVolatile(LandingField field, LandingMemory memory)
    {
        for (uint at = 0; at < field.Size; at++)
            if (memory.IsVolatile(field.Address + at)) return true;

        return false;
    }

    private static FieldTarget Named(LandingField field, PlacedBlock block, LandingMemory memory, RuleCatalog catalog) => field.Name switch
    {
        LiveObjectName { Field: null } live => new UnnamedFieldTarget(Owner(live, field.Address - live.OffsetInObject, memory, catalog).Owner, live.OffsetInObject),
        LiveObjectName { Field.Name: var named } live => Of(live, field.Address - live.OffsetInObject, named, memory, catalog),
        LayerAssetName asset => Claim(new FieldOwner("asset", Chain(asset.Asset.Class), asset.Asset.Name, null, asset.Asset.Id), asset.Field is { } named ? Indexless(named.Name) : null, asset.OffsetInAsset),
        AssetDirectoryName directory => Claim(Single("asset-dir", directory.Asset.Name, directory.Record, directory.Asset.Id), directory.Field?.Name, directory.OffsetInRecord),
        PointerEntryName pointers => new RuleTarget(new FieldOwner("pointer-array", [CatalogNames.AnyArray, pointers.Array], null, pointers.Entry, null), CatalogNames.Entry),
        SceneName scene => Claim(Single("scene"), scene.Field?.Name, scene.OffsetInScene),
        WalkRecordName walk => Claim(Single("walk", element: walk.Record), walk.Field?.Name, walk.Offset),
        ModelInstanceName model => Claim(Single("model", element: model.Instance), model.Field?.Name, model.OffsetInInstance),
        ModelPoolHeaderName pool => Claim(Single("pool"), pool.Field?.Name, pool.OffsetInHeader),
        RecordArrayName records => Claim(new FieldOwner("record", [records.Array], null, records.Record, null), records.Field?.Name, records.OffsetInRecord),
        EnvName env => new UnnamedFieldTarget(Single("env"), env.OffsetInEnv),
        ParticlePoolName particles => new UnnamedFieldTarget(Single("particle-pool", element: particles.Chunk), particles.OffsetInChunk),
        LookupEntryName lookup => new LookupTarget(lookup),
        LayerPaddingName or LayerSlackName => new VerdictTarget(EngineVerdict.Padding),
        ModelMatrixName => new VerdictTarget(EngineVerdict.Volatile),
        UnknownRegionName unknown => new UnknownRegionTarget(unknown.Caller),
        _ => new UnknownRegionTarget(block.Request.Caller),
    };

    /// <summary>
    /// Finds the target of a live object's field, as a rule claims it.
    /// </summary>
    /// <param name="live">The object.</param>
    /// <param name="objectAddress">The object's first byte.</param>
    /// <param name="field">The field, from its layout or one every live object has, such as <see cref="CatalogNames.LookupUnfindable"/>.</param>
    /// <param name="memory">The landing's memory, which the object's discriminators are read from.</param>
    /// <param name="catalog">The catalog, whose discriminators and claims decide the chain.</param>
    /// <returns>A <see cref="RuleTarget"/>, or an <see cref="UnreadDiscriminatorTarget"/>.</returns>
    public static FieldTarget Of(LiveObjectName live, uint objectAddress, string field, LandingMemory memory, RuleCatalog catalog)
    {
        (FieldOwner owner, string? unread) = Owner(live, objectAddress, memory, catalog);

        return unread is not null && IsClaimedBelow(catalog, owner.Type, field) ? new UnreadDiscriminatorTarget(owner, field, unread) : new RuleTarget(owner, field);
    }

    private static (FieldOwner Owner, string? Unread) Owner(LiveObjectName live, uint objectAddress, LandingMemory memory, RuleCatalog catalog)
    {
        List<string> chain = [.. live.Type.Chain];
        string? unread = null;

        while (catalog.Names.Discriminators.FirstOrDefault(by => by.Region is Live && by.Type == chain[^1]) is { } discriminator)
        {
            if (Subtype(discriminator, live, objectAddress, memory) is not { } value)
            {
                unread = discriminator.Field;
                break;
            }

            chain.Add($"{chain[^1]}/{value}");
        }

        return (new FieldOwner(Live, chain, live.Asset?.Name, live.Element, live.Id), unread);
    }

    private static string? Subtype(Discriminator discriminator, LiveObjectName live, uint objectAddress, LandingMemory memory)
    {
        if (live.Type.Fields.FirstOrDefault(field => field.Name == discriminator.Field) is not { Size: <= sizeof(ulong) } field) return null;

        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        bytes.Clear();
        if (memory.Read(objectAddress + field.Offset, bytes[..(int)field.Size]) is null) return null;

        ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        return discriminator.Values is { } values && Enum.GetName(values, Enum.ToObject(values, value)) is { } name
            ? name
            : string.Create(CultureInfo.InvariantCulture, $"0x{value:X2}");
    }

    private static bool IsClaimedBelow(RuleCatalog catalog, string type, string field)
    {
        bool Below(string region, CatalogType claimed, IReadOnlyList<string> fields) =>
            region is Live && claimed.Name != type && claimed.Chain.Contains(type) && fields.Contains(field);

        return catalog.Rules.Any(rule => Below(rule.Region, rule.Type, rule.Fields))
            || catalog.Hypotheses.Any(hypothesis => Below(hypothesis.Region, hypothesis.Type, hypothesis.Fields));
    }

    private static FieldTarget Claim(FieldOwner owner, string? field, uint offset) =>
        field is null ? new UnnamedFieldTarget(owner, offset) : new RuleTarget(owner, field);

    private static FieldOwner Single(string region, string? objectName = null, int? element = null, uint? id = null) =>
        new(region, [region], objectName, element, id);

    private static string[] Chain(Type? type) => type is null || type == typeof(Asset) ? [] : [.. Chain(type.BaseType), type.Name];

    private static string Indexless(string path) => Index().Replace(path, "[]");

    [GeneratedRegex(@"\[\d+\]")]
    private static partial Regex Index();
}
