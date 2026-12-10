using BowlBuster.Platforms;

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
/// The names the catalog can use on a platform: the regions with their types and fields, and the conditions an outcome
/// can test.
/// </summary>
public sealed class CatalogNames
{
    /// <summary>The field every live object has for a lookup that can no longer find it.</summary>
    public const string LookupUnfindable = "lookup.unfindable";

    /// <summary>The field every live object has for a lookup that finds an invalid pointer in its place.</summary>
    public const string LookupInvalid = "lookup.invalid";

    /// <summary>The field of a pointer array's entry.</summary>
    public const string Entry = "entry";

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
            Live(profile.Live),
            Single("asset-dir", profile.Live.DirectoryRecord.Fields),
            Region("pointer-array", scene.PointerArrays.Select(static array => array.Name).Append(SceneStructures.GroupItems).Select(static array => (array, (IEnumerable<string>)[Entry]))),
            Single("scene", scene.Scene.Fields),
            Single("walk", scene.WalkRecord.Fields),
            Single("model", profile.Pools.InstanceFields),
            Single("pool", profile.Pools.HeaderFields),
            Region("record", scene.RecordArrays.Select(static array => (array.Name, FieldNames(array.Record.Fields)))),
        ];
        Regions = regions.ToDictionary(static region => region.Name);

        Dictionary<string, ConditionValues> conditions = new()
        {
            ["written"] = new NamedValues(["zero", "4.1f", "both"]),
            ["write"] = new NamedValues(["whole", "partial"]),
            ["platform"] = new NamedValues([profile.Platform]),
            ["scene"] = SceneValues.Instance,
        };
        foreach (PredicateDeclaration predicate in Predicates.All) conditions.Add(predicate.Name, predicate.Values);
        Conditions = conditions;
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

    private static CatalogRegion Single(string name, IReadOnlyList<LiveField> fields) => Region(name, [(name, FieldNames(fields))]);

    private static CatalogRegion Region(string name, IEnumerable<(string Type, IEnumerable<string> Fields)> types) =>
        new(name, types.ToDictionary(static type => type.Type, static type => new CatalogType(type.Type, [type.Type], type.Fields.ToHashSet(StringComparer.Ordinal))));

    private static IEnumerable<string> FieldNames(IEnumerable<LiveField> fields) => fields.Select(static field => field.Name);

    private static HashSet<string> Names(IEnumerable<LiveField> fields, IEnumerable<string> extra) =>
        FieldNames(fields).Concat(extra).ToHashSet(StringComparer.Ordinal);
}
