using BowlBuster.Catalog;
using BowlBuster.Classification;
using System.Text.RegularExpressions;

namespace BowlBuster.Sweeps;

/// <summary>
/// What to find among a sweep's landings: one of whose rulings has everything asked of it, and none of whose rulings has
/// anything ruled out.
/// </summary>
public sealed partial record SweepQuery
{
    /// <summary>A kind of effect the ruling has, at any time.</summary>
    public string? Effect { get; init; }

    /// <summary>The ID of the rule that applies, alone or followed by a slash and the ID of its outcome.</summary>
    public string? Rule { get; init; }

    /// <summary>
    /// The field written, as <c>&lt;type&gt;.&lt;field&gt;</c> with the catalog's names. The type covers those that
    /// derive from it. <c>[]</c> in the field is any index and <c>[2]</c> only that one; a field no layout names is its
    /// offset, as <c>+0x24</c>.
    /// </summary>
    public string? Field { get; init; }

    /// <summary>What is written there, as the <c>written</c> condition gives it.</summary>
    public string? Written { get; init; }

    /// <summary>The asset name of the object written, ignoring case.</summary>
    public string? ObjectName { get; init; }

    /// <summary>Whether to leave out a landing any ruling of which crashes, or is suspected to.</summary>
    public bool NoSuspectedCrash { get; init; }

    /// <summary>Whether to leave out a landing any ruling of which has an unknown other than a suspected crash.</summary>
    public bool NoUnknowns { get; init; }

    /// <summary>
    /// Tells what is wrong with the query: nothing asked for, or a name the catalog doesn't have. An object's name isn't
    /// checked, since the catalog doesn't list them.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The problems, none when the query can run.</returns>
    public IReadOnlyList<string> Problems(RuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return
        [
            .. new[]
            {
                this is { Effect: null, Rule: null, Field: null, ObjectName: null } ? "Name an effect, a rule, a field or an object to find." : null,
                Effect is { } effect && (effect is Catalog.Effect.NoneKind || !catalog.Vocabulary.EffectKinds.ContainsKey(effect)) ? $"'{effect}' isn't an effect the catalog has." : null,
                RuleProblem(catalog),
                Field is { } field && TypesOf(catalog.Names, field).Count is 0 ? $"'{field}' isn't <type>.<field> with a type and a field the catalog has." : null,
                Written is { } written && !catalog.Names.Conditions[CatalogNames.Written].Accepts(written)
                    ? $"'{written}' isn't what a landing writes: {string.Join(", ", catalog.Names.Conditions[CatalogNames.Written].All!)}." : null,
            }.OfType<string>(),
        ];
    }

    /// <summary>
    /// Makes the test of whether a ruling has everything asked of it.
    /// </summary>
    internal Func<StoredRuling, Ruling, bool> Selector(RuleCatalog catalog)
    {
        IReadOnlyList<(string Region, CatalogType Type)> types = Field is null ? [] : TypesOf(catalog.Names, Field);
        string? name = Field is null ? null : Split(Field).Name;

        return (stored, ruling) =>
            (Effect is null || ruling.Effects.Any(effect => effect.Kind == Effect))
            && (Rule is null || Rule == stored.Rule || Rule == $"{stored.Rule}/{stored.Outcome}")
            && (Written is null || Written == stored.Written)
            && (ObjectName is null || string.Equals(ObjectName, stored.Place?.ObjectName, StringComparison.OrdinalIgnoreCase))
            && (name is null || IsField(stored.Place));

        bool IsField(StoredPlace? place) =>
            place is { Region: { } region, Type: { } type, Name: { } field }
            && (field == name || AnyIndex(field) == name)
            && types.Any(wanted => wanted.Region == region && catalog.Names.TryFindType(region, type, out CatalogType? found, out _) && found.Chain.Contains(wanted.Type.Name));
    }

    /// <summary>
    /// Whether a landing with this ruling is left out.
    /// </summary>
    internal bool RulesOut(Ruling ruling) =>
        (NoSuspectedCrash && ruling is ({ Crash: not null } or { Unknown.Reason: RuleReader.SuspectedCrash }))
        || (NoUnknowns && ruling.Unknown is { Reason: not RuleReader.SuspectedCrash });

    private string? RuleProblem(RuleCatalog catalog)
    {
        if (Rule is null) return null;

        string[] parts = Rule.Split('/', 2);
        if (catalog.Rules.FirstOrDefault(rule => rule.Id == parts[0]) is not { } found) return $"'{parts[0]}' isn't a rule the catalog has.";

        return parts is [_, var outcome] && found.Outcomes.All(other => other.Id != outcome)
            ? $"'{found.Id}' has no outcome '{outcome}': it has {string.Join(", ", found.Outcomes.Select(static other => other.Id))}."
            : null;
    }

    private static IReadOnlyList<(string Region, CatalogType Type)> TypesOf(CatalogNames names, string field)
    {
        (string type, string name) = Split(field);
        return
        [
            .. names.Regions.Keys
                .Select(region => (Region: region, Type: names.TryFindType(region, type, out CatalogType? found, out _) ? found : null))
                .Where(found => found.Type is not null && (Offset().IsMatch(name) || found.Type.Fields.Contains(AnyIndex(name))))
                .Select(static found => (found.Region, found.Type!)),
        ];
    }

    private static (string Type, string Name) Split(string field) => field.Split('.', 2) is [var type, var name] ? (type, name) : (field, "");

    private static string AnyIndex(string field) => Index().Replace(field, "[]");

    [GeneratedRegex(@"\[\d+\]")]
    private static partial Regex Index();

    [GeneratedRegex("^\\+0x[0-9A-F]+$")]
    private static partial Regex Offset();
}
