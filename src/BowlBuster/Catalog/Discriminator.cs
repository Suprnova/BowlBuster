using System.Globalization;
using System.Text.RegularExpressions;

namespace BowlBuster.Catalog;

/// <summary>
/// The field whose value splits a type into subtypes, as <c>types.yaml</c> declares it. A subtype is written as its
/// type, a slash and the value: <c>PLAT/Mechanism</c>, or <c>PLAT/0x0E</c> for a value with no name.
/// </summary>
/// <param name="Region">The region of the type.</param>
/// <param name="Type">The type it splits, itself a subtype when the discriminator is a second one.</param>
/// <param name="Field">The field whose value selects the subtype.</param>
/// <param name="Values">
/// The EvilHop enum that names the field's values, or <see langword="null"/> when nothing names them and every subtype
/// is written by number.
/// </param>
public sealed partial record Discriminator(string Region, string Type, string Field, Type? Values)
{
    /// <summary>
    /// Tells what is wrong with a subtype's value, if anything. A value is an enum member's name, or a number no member
    /// has, written as <c>0x</c> and at least two upper-case hexadecimal digits with no extra leading zeros.
    /// </summary>
    /// <param name="value">The value as a subtype writes it, after the last slash.</param>
    /// <returns>The problem, or <see langword="null"/> when the value is well written.</returns>
    public string? ProblemWith(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (Values is not null && Enum.GetNames(Values).Contains(value, StringComparer.Ordinal)) return null;

        if (!Number().IsMatch(value) || !ulong.TryParse(value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong number))
            return Values is null
                ? $"'{value}' isn't a number written as 0x and upper-case hexadecimal digits, and {Field} has no enum that names its values."
                : $"'{value}' is neither a {Values.Name} nor a number written as 0x and upper-case hexadecimal digits.";

        string canonical = $"0x{number:X2}";
        if (value != canonical) return $"write the value {value} as {canonical}.";

        return Values is not null && NameOf(Values, number) is { } name ? $"write the value {value} as {name}." : null;
    }

    private static string? NameOf(Type values, ulong number) => Enum.GetNames(values).FirstOrDefault(name =>
        Convert.ToDecimal(Convert.ChangeType(Enum.Parse(values, name), Enum.GetUnderlyingType(values), CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) == number);

    [GeneratedRegex("^0x[0-9A-F]+$")]
    private static partial Regex Number();
}
