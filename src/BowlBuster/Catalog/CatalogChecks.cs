using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace BowlBuster.Catalog;

/// <summary>
/// The checks catalog files share: names, the type and fields a rule or hypothesis is for, and the conditions of a
/// <c>when</c>.
/// </summary>
internal static partial class CatalogChecks
{
    public const string Render = "render";

    public static bool IsName([NotNullWhen(true)] string? name) => name is not null && Name().IsMatch(name);

    public static string[] ReadFields(List<string?>? written, string region, CatalogType type, string where, List<string> problems)
    {
        string[] fields = [.. (written ?? []).Select(static field => field ?? "")];
        if (region is Render && fields.Length > 0) problems.Add($"{where}: the render region has no fields; a landing there is classified once.");
        else if (region is not Render && fields.Length is 0) problems.Add($"{where}: it names no fields.");
        else
            foreach (string field in fields.Where(field => !type.Fields.Contains(field)))
                problems.Add($"{where}: {type.Name} has no field '{field}'.");
        foreach (string field in fields.GroupBy(static field => field).Where(static group => group.Count() > 1).Select(static group => group.Key))
            problems.Add($"{where}: it names '{field}' twice.");
        return fields;
    }

    public static CatalogType? FindType(string? region, string? type, string owner, CatalogNames names, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(region))
            problems.Add($"{owner} names no region.");
        else if (type is not null)
            return names.TryFindType(region, type, out CatalogType? found, out string? problem) ? found : Add($"{owner}'s type: {problem}");
        else if (!names.Regions.TryGetValue(region, out CatalogRegion? named))
            problems.Add($"{owner}'s type: {CatalogNames.NoRegion(region)}");
        else if (named.Sole is { } sole)
            return sole;
        else
            problems.Add($"{owner} names no type, and region '{region}' has several.");
        return null;

        CatalogType? Add(string problem)
        {
            problems.Add(problem);
            return null;
        }
    }

    public static Dictionary<string, IReadOnlyList<string>> ReadWhen(Dictionary<string, object?>? when, string? region, string where, CatalogNames names, List<string> problems)
    {
        if (when is { Count: 0 }) problems.Add($"{where}: 'when' is empty; leave it out instead.");

        Dictionary<string, IReadOnlyList<string>> read = [];
        foreach ((string name, object? value) in when ?? [])
        {
            string[] values = value switch
            {
                string single => [single],
                IEnumerable<object?> list => [.. list.Select(static item => item as string ?? "")],
                _ => [],
            };

            if (name is "object" or "object.type" or "type")
                problems.Add($"{where}: the type and the object are chosen on their own, so 'when' can't test '{name}'.");
            else if (region is Render && name is CatalogNames.Written or CatalogNames.Write)
                problems.Add($"{where}: the render path is classified once per landing, with no field, so 'when' can't test '{name}'.");
            else if (!names.Conditions.TryGetValue(name, out ConditionValues? accepted))
                problems.Add($"{where}: there is no condition '{name}'.");
            else if (values.Length is 0)
                problems.Add($"{where}: condition '{name}' needs a value or a list of values.");
            else
                foreach (string bad in values.Where(item => !accepted.Accepts(item)))
                    problems.Add($"{where}: condition '{name}' can't be '{bad}'.");

            read[name] = values;
        }

        return read;
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    private static partial Regex Name();
}
