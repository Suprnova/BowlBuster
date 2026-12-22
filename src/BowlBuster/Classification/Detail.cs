namespace BowlBuster.Classification;

/// <summary>
/// How much of a landing's classification is printed, and how its values are.
/// </summary>
public enum Detail
{
    /// <summary>What happens to each field, with values printed as their field's kind.</summary>
    Brief,

    /// <summary>Everything the classification holds, with the hexadecimal beside each value where it says more.</summary>
    Full,

    /// <summary>As <see cref="Brief"/>, with values in hexadecimal only.</summary>
    Hex,
}
