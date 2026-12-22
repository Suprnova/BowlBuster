using BowlBuster.Discs;
using BowlBuster.Platforms;
using EvilHop.Assets;
using EvilHop.Serialization;
using System.Diagnostics.CodeAnalysis;

namespace BowlBuster.Catalog;

/// <summary>
/// A kind of block the catalog's rules are written for, and the types its blocks are laid out as.
/// </summary>
/// <param name="Name">The region's name, as a rule file names it.</param>
/// <param name="Types">The region's types by name. A region whose blocks share one layout has one type, named after the region.</param>
public sealed record CatalogRegion(string Name, IReadOnlyDictionary<string, CatalogType> Types)
{
    /// <summary>
    /// The region's one type when its blocks share one layout, which a rule file may leave unnamed, or
    /// <see langword="null"/> when it has several.
    /// </summary>
    public CatalogType? Sole => Types.Count is 1 ? Types.Values.Single() : null;
}

/// <summary>
/// A type a rule can claim fields on.
/// </summary>
/// <param name="Name">The type's name.</param>
/// <param name="Chain">The type and the wider types it belongs to, most general first, ending with <paramref name="Name"/>.</param>
/// <param name="Fields">The fields a rule on the type can claim: its own, and for a family, every field a type in it lays out.</param>
public sealed record CatalogType(string Name, IReadOnlyList<string> Chain, IReadOnlySet<string> Fields);

/// <summary>
/// The names the catalog can use on a platform: the regions with their types and fields, the subtypes
/// <c>types.yaml</c> splits them into, and the conditions an outcome can test.
/// </summary>
public sealed class CatalogNames
{
    /// <summary>The field every live object has for a lookup that can no longer find it.</summary>
    public const string LookupUnfindable = "lookup.unfindable";

    /// <summary>The field every live object has for a lookup that finds an invalid pointer in its place.</summary>
    public const string LookupInvalid = "lookup.invalid";

    /// <summary>The field of a pointer array's entry.</summary>
    public const string Entry = "entry";

    /// <summary>The type every pointer array is, whatever its own name.</summary>
    public const string AnyArray = "array";

    /// <summary>The condition that says which value the landing writes to the field.</summary>
    public const string Written = "written";

    /// <summary>The value of <see cref="Written"/> for a field only the zero word lands on.</summary>
    public const string WrittenZero = "zero";

    /// <summary>The value of <see cref="Written"/> for a field only float words land on.</summary>
    public const string WrittenFloat = "4.1f";

    /// <summary>The value of <see cref="Written"/> for a field both the zero word and a float word land on.</summary>
    public const string WrittenBoth = "both";

    /// <summary>The condition that says how much of the field the landing writes.</summary>
    public const string Write = "write";

    /// <summary>The value of <see cref="Write"/> for a field the landing writes every byte of.</summary>
    public const string WriteWhole = "whole";

    /// <summary>The value of <see cref="Write"/> for a field the landing leaves some bytes of.</summary>
    public const string WritePartial = "partial";

    /// <summary>The condition that is the platform the landing is on.</summary>
    public const string Platform = "platform";

    /// <summary>The condition that is the scene of the load the landing is in.</summary>
    public const string Scene = "scene";

    /// <summary>
    /// Builds the names a platform's layouts give.
    /// </summary>
    /// <param name="profile">The platform's profile.</param>
    public CatalogNames(PlatformProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        SceneStructures scene = profile.Scene;
        CatalogRegion[] regions =
        [
            Single("render", []),
            Assets(AssetFormat.Of(profile)),
            Live(profile.Live),
            Single("asset-dir", profile.Live.DirectoryRecord.Fields),
            PointerArrays([.. scene.PointerArrays.Select(static array => array.Name), SceneStructures.GroupItems]),
            Single("scene", scene.Scene.Fields),
            Single("walk", scene.WalkRecord.Fields),
            Single("model", profile.Pools.InstanceFields),
            Single("pool", profile.Pools.HeaderFields),
            Region("record", scene.RecordArrays.Select(static array => (array.Name, FieldNames(array.Record.Fields)))),
        ];
        Regions = regions.ToDictionary(static region => region.Name);

        Dictionary<string, ConditionValues> conditions = new()
        {
            [Written] = new NamedValues([WrittenZero, WrittenFloat, WrittenBoth]),
            [Write] = new NamedValues([WriteWhole, WritePartial]),
            [Platform] = new NamedValues([profile.Platform]),
            [Scene] = SceneValues.Instance,
        };
        foreach (PredicateDeclaration predicate in Predicates.All) conditions.Add(predicate.Name, predicate.Values);
        Conditions = conditions;
        Discriminators = [];
    }

    private CatalogNames(CatalogNames names, IReadOnlyList<Discriminator> discriminators)
    {
        Regions = names.Regions;
        Conditions = names.Conditions;
        Discriminators = discriminators;
    }

    /// <summary>
    /// The regions by name.
    /// </summary>
    public IReadOnlyDictionary<string, CatalogRegion> Regions { get; }

    /// <summary>
    /// Every condition an outcome's <c>when</c> can test, by name, with its values: what was written, how much of the
    /// field, the platform, the scene, and the predicates.
    /// </summary>
    public IReadOnlyDictionary<string, ConditionValues> Conditions { get; }

    /// <summary>
    /// The discriminators that split types into subtypes.
    /// </summary>
    public IReadOnlyList<Discriminator> Discriminators { get; }

    /// <summary>
    /// Reads <c>types.yaml</c>'s discriminators and adds them to these names.
    /// </summary>
    /// <param name="reader">The YAML to read.</param>
    /// <param name="source">What the YAML comes from, named by the exception when it has problems.</param>
    /// <returns>These names with the subtypes the discriminators give.</returns>
    /// <exception cref="CatalogException">
    /// The YAML is invalid, names a region or type there is none of, a field its type doesn't have, or an enum EvilHop
    /// doesn't have exactly one of.
    /// </exception>
    public CatalogNames WithSubtypes(TextReader reader, string source = "types.yaml")
    {
        ArgumentNullException.ThrowIfNull(reader);
        return WithDiscriminators(TypesReader.Read(reader, source, this));
    }

    /// <summary>
    /// Finds a type or a subtype. A subtype has its type's fields, and its chain continues its type's.
    /// </summary>
    /// <param name="region">The region.</param>
    /// <param name="type">The type, or a subtype written as its type, a slash and the value (<c>PLAT/Mechanism</c>).</param>
    /// <param name="found">The type, when there is one.</param>
    /// <param name="problem">Why there is none, when there isn't.</param>
    /// <returns><see langword="true"/> when the region has the type.</returns>
    public bool TryFindType(string region, string type, [NotNullWhen(true)] out CatalogType? found, [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(type);
        found = null;
        problem = null;
        int slash = type.LastIndexOf('/');

        if (!Regions.TryGetValue(region, out CatalogRegion? named))
            problem = NoRegion(region);
        else if (named.Types.TryGetValue(type, out found))
            return true;
        else if (slash < 0)
            problem = $"region '{region}' has no type '{type}'.";
        else if (TryFindType(region, type[..slash], out CatalogType? parent, out problem))
        {
            problem = Discriminators.SingleOrDefault(by => by.Region == region && by.Type == parent.Name) is { } discriminator
                ? discriminator.ProblemWith(type[(slash + 1)..])
                : $"'{parent.Name}' has no subtypes: types.yaml gives it no discriminator.";
            if (problem is null) found = new CatalogType(type, [.. parent.Chain, type], parent.Fields);
        }

        return found is not null;
    }

    internal static string NoRegion(string region) => $"there is no region '{region}'.";

    internal CatalogNames WithDiscriminators(IReadOnlyList<Discriminator> discriminators) => new(this, discriminators);

    private static CatalogRegion Assets(FormatProfile format) => new("asset", FieldPaths.ClassesOf(format)
        .Select(assetClass => new CatalogType(
            assetClass.Name,
            AssetFormat.ChainOf(assetClass),
            FieldPaths.Of(assetClass, format).Select(static field => field.Path).ToHashSet(StringComparer.Ordinal)))
        .ToDictionary(static type => type.Name));

    private static CatalogRegion Live(LiveLayouts live)
    {
        string[] everyObject = [LookupUnfindable, LookupInvalid];

        IEnumerable<CatalogType> families = live.Types
            .SelectMany(static type => Ancestry(type.Family).Select(family => (Family: family, Type: type)))
            .GroupBy(static pair => pair.Family)
            .Select(group => new CatalogType(group.Key.Name, [.. group.Key.Chain], Names(group.SelectMany(static pair => pair.Type.Fields), everyObject)));
        IEnumerable<CatalogType> types = live.Types.Select(type => new CatalogType(type.Name, type.Chain, Names(type.Fields, everyObject)));

        return new CatalogRegion("live", families.Concat(types).ToDictionary(static type => type.Name));
    }

    private static IEnumerable<LiveFamily> Ancestry(LiveFamily? family)
    {
        for (; family is not null; family = family.Parent) yield return family;
    }

    private static CatalogRegion PointerArrays(IEnumerable<string> arrays)
    {
        HashSet<string> fields = [Entry];

        return new CatalogRegion("pointer-array", arrays
            .Select(array => new CatalogType(array, [AnyArray, array], fields))
            .Prepend(new CatalogType(AnyArray, [AnyArray], fields))
            .ToDictionary(static type => type.Name));
    }

    private static CatalogRegion Single(string name, IReadOnlyList<LiveField> fields) => Region(name, [(name, FieldNames(fields))]);

    private static CatalogRegion Region(string name, IEnumerable<(string Type, IEnumerable<string> Fields)> types) =>
        new(name, types.ToDictionary(static type => type.Type, static type => new CatalogType(type.Type, [type.Type], type.Fields.ToHashSet(StringComparer.Ordinal))));

    private static IEnumerable<string> FieldNames(IEnumerable<LiveField> fields) => fields.Select(static field => field.Name);

    private static HashSet<string> Names(IEnumerable<LiveField> fields, IEnumerable<string> extra) =>
        FieldNames(fields).Concat(extra).ToHashSet(StringComparer.Ordinal);
}
