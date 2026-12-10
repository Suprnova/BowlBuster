using System.Globalization;
using System.Text.RegularExpressions;

namespace BowlBuster.Catalog;

/// <summary>
/// The values a condition in an outcome's <c>when</c> can take, as the catalog writes them.
/// </summary>
public abstract record ConditionValues
{
    /// <summary>
    /// Every value the condition can take, which a rule that covers it must map, or <see langword="null"/> when they
    /// can't be listed and no rule can cover the condition.
    /// </summary>
    public abstract IReadOnlyList<string>? All { get; }

    /// <summary>
    /// Tells whether the condition can take a value.
    /// </summary>
    /// <param name="value">The value as the catalog writes it.</param>
    /// <returns><see langword="true"/> when the condition can take <paramref name="value"/>.</returns>
    public abstract bool Accepts(string value);
}

/// <summary>
/// A condition that is <c>true</c> or <c>false</c>.
/// </summary>
public sealed record FlagValues : ConditionValues
{
    /// <summary>The values of every flag condition.</summary>
    public static FlagValues Instance { get; } = new();

    /// <inheritdoc/>
    public override IReadOnlyList<string> All { get; } = ["true", "false"];

    /// <inheritdoc/>
    public override bool Accepts(string value) => value is "true" or "false";
}

/// <summary>
/// A condition that takes one of a fixed list of names.
/// </summary>
/// <param name="Names">The names, in the order a rule that covers the condition is expected to map them.</param>
public sealed record NamedValues(IReadOnlyList<string> Names) : ConditionValues
{
    /// <inheritdoc/>
    public override IReadOnlyList<string> All => Names;

    /// <inheritdoc/>
    public override bool Accepts(string value) => Names.Contains(value, StringComparer.Ordinal);
}

/// <summary>
/// A condition that is a count, written in decimal, or <c>unknown</c> when it can't be computed.
/// </summary>
public sealed record CountValues : ConditionValues
{
    /// <summary>The values of every count condition.</summary>
    public static CountValues Instance { get; } = new();

    /// <inheritdoc/>
    public override IReadOnlyList<string>? All => null;

    /// <inheritdoc/>
    public override bool Accepts(string value) =>
        value is "unknown" || uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _);
}

/// <summary>
/// A condition that is a scene, written as its tag.
/// </summary>
public sealed partial record SceneValues : ConditionValues
{
    /// <summary>The values of every scene condition.</summary>
    public static SceneValues Instance { get; } = new();

    /// <inheritdoc/>
    public override IReadOnlyList<string>? All => null;

    /// <inheritdoc/>
    public override bool Accepts(string value) => SceneTag().IsMatch(value);

    [GeneratedRegex("^[A-Z0-9]{4}$")]
    private static partial Regex SceneTag();
}
