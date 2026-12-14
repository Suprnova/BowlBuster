namespace BowlBuster.Classification;

/// <summary>
/// The value of a condition for one field, as the catalog writes it, or the reason it has none.
/// </summary>
public readonly record struct ConditionValue
{
    private ConditionValue(string? value, Unavailable? reason)
    {
        Value = value;
        Reason = reason;
    }

    /// <summary>
    /// The value as the catalog writes it, or <see langword="null"/> when it is unavailable.
    /// </summary>
    public string? Value { get; }

    /// <summary>
    /// Why the value is unavailable, or <see langword="null"/> when it is known.
    /// </summary>
    public Unavailable? Reason { get; }

    /// <summary>
    /// A known value.
    /// </summary>
    /// <param name="value">The value as the catalog writes it.</param>
    /// <returns>The value.</returns>
    public static ConditionValue Of(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(value, null);
    }

    /// <summary>
    /// A known flag, written <c>true</c> or <c>false</c>.
    /// </summary>
    /// <param name="value">The flag.</param>
    /// <returns>The value.</returns>
    public static ConditionValue Of(bool value) => new(value ? "true" : "false", null);

    /// <summary>
    /// A value that can't be known.
    /// </summary>
    /// <param name="reason">Why.</param>
    /// <returns>The unavailable value.</returns>
    public static ConditionValue Missing(Unavailable reason) => new(null, reason);

    /// <summary>
    /// Tells whether the value is one of a condition's values.
    /// </summary>
    /// <param name="values">The values an outcome's <c>when</c> lists for the condition.</param>
    /// <returns>Whether it is, or <see langword="null"/> when the value is unavailable.</returns>
    public bool? IsAnyOf(IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Value is null ? null : values.Contains(Value, StringComparer.Ordinal);
    }
}

/// <summary>
/// Why a condition's value can't be known.
/// </summary>
public enum Unavailable
{
    /// <summary>The predicate has no implementation on the landing's platform: <c>no-predicate</c>.</summary>
    NoPredicate,

    /// <summary>The value needs original bytes nothing holds: <c>no-original-bytes</c>.</summary>
    NoOriginalBytes,

    /// <summary>The value needs original bytes the game rebuilds every frame: <c>volatile-original</c>.</summary>
    VolatileOriginal,
}

/// <summary>
/// Extends <see cref="Unavailable"/>.
/// </summary>
public static class UnavailableReasons
{
    /// <summary>
    /// The unknown reason a value unavailable for this reason gives, as the vocabulary declares it.
    /// </summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The unknown reason's name.</returns>
    public static string ReasonName(this Unavailable reason) => reason switch
    {
        Unavailable.NoPredicate => "no-predicate",
        Unavailable.NoOriginalBytes => "no-original-bytes",
        Unavailable.VolatileOriginal => "volatile-original",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
