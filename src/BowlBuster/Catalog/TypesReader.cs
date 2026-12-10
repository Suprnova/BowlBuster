using EvilHop.Assets;
using System.ComponentModel;

namespace BowlBuster.Catalog;

/// <summary>
/// Reads and validates <c>types.yaml</c>: per region, each type's discriminator.
/// </summary>
internal static class TypesReader
{
    private static readonly ILookup<string, Type> EvilHopEnums = typeof(Asset).Assembly
        .GetExportedTypes()
        .Where(static type => type.IsEnum)
        .ToLookup(static type => type.Name, StringComparer.Ordinal);

    public static List<Discriminator> Read(TextReader reader, string source, CatalogNames names)
    {
        Dictionary<string, Dictionary<string, Entry?>?> document = CatalogYaml.Read<Dictionary<string, Dictionary<string, Entry?>?>>(reader, source);

        List<string> problems = [];
        List<Discriminator> discriminators = [];
        var entries = document
            .SelectMany(static region => (region.Value ?? []).Select(type => (Region: region.Key, Type: type.Key, Entry: type.Value ?? new Entry())))
            .OrderBy(static entry => entry.Type.Count(static character => character is '/'));

        foreach (var (region, typeName, entry) in entries)
        {
            string where = $"Type '{typeName}' in region '{region}'";
            if (!names.WithDiscriminators(discriminators).TryFindType(region, typeName, out CatalogType? type, out string? problem))
            {
                problems.Add($"{where}: {problem}");
                continue;
            }

            int before = problems.Count;
            if (string.IsNullOrWhiteSpace(entry.By)) problems.Add($"{where}: 'by' names no field.");
            else if (!type.Fields.Contains(entry.By)) problems.Add($"{where}: it has no field '{entry.By}'.");

            Type? values = null;
            if (entry.Values is not null)
            {
                Type[] found = [.. EvilHopEnums[entry.Values]];
                if (found.Length is 1) values = found[0];
                else problems.Add($"{where}: EvilHop has {(found.Length is 0 ? "no" : "more than one")} enum named '{entry.Values}'.");
            }

            if (problems.Count == before) discriminators.Add(new Discriminator(region, type.Name, entry.By!, values));
        }

        return problems.Count is 0 ? discriminators : throw new CatalogException(source, problems);
    }

    internal sealed class Entry
    {
        [Description("The field whose value selects the subtype. The type must have it.")]
        public string? By { get; set; }

        [Description("The EvilHop enum that names the field's values. Without one, subtypes are written by number.")]
        public string? Values { get; set; }
    }
}
