namespace BowlBuster.Catalog;

/// <summary>
/// An idea about what landing on some fields does that no run has settled, or a result the rules don't reflect yet. It
/// never changes a classification: a landing that matches it lists it, so a landing that would test the idea says so.
/// </summary>
/// <param name="Id">The hypothesis's ID, which is also its file's name.</param>
/// <param name="Region">The region of the blocks it is about.</param>
/// <param name="Type">The type, or subtype, whose fields it is about.</param>
/// <param name="Fields">The fields it is about; none in the render region.</param>
/// <param name="Idea">What the landing might do, in plain English.</param>
/// <param name="Basis">The sections of the design, the readings of the executable and the runs the idea rests on.</param>
/// <param name="Result">Whether a run has settled it.</param>
public sealed record Hypothesis(
    string Id, string Region, CatalogType Type, IReadOnlyList<string> Fields, string Idea, IReadOnlyList<string> Basis, HypothesisResult Result)
{
    /// <summary>
    /// The exact asset name of the one object it is about, or <see langword="null"/> for every object of its type.
    /// </summary>
    public string? ObjectName { get; init; }

    /// <summary>
    /// The conditions a landing must also match, in a rule outcome's form. Empty when there are none.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> When { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>
    /// The runs and recordings that settled it; none while it is <see cref="HypothesisResult.Open"/>.
    /// </summary>
    public IReadOnlyList<Evidence> Evidence { get; init; } = [];

    /// <summary>
    /// Technical notes. Read by people only.
    /// </summary>
    public string? Notes { get; init; }

    /// <summary>
    /// Reads one hypothesis file and checks it against the names it may use.
    /// </summary>
    /// <param name="reader">The YAML to read.</param>
    /// <param name="names">The regions, types, fields and conditions it may name.</param>
    /// <param name="source">The file's name, which its ID must match, and which the exception names when it has problems.</param>
    /// <returns>The hypothesis.</returns>
    /// <exception cref="CatalogException">The YAML is invalid or the hypothesis breaks the catalog's rules.</exception>
    public static Hypothesis ReadFile(TextReader reader, CatalogNames names, string source)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(source);
        return HypothesisReader.Read(reader, names, source);
    }
}

/// <summary>
/// Whether a run has settled a <see cref="Hypothesis"/>.
/// </summary>
public enum HypothesisResult
{
    /// <summary>No run has settled it.</summary>
    Open,

    /// <summary>A run showed it. It is deleted once a rule outcome carries it.</summary>
    Confirmed,

    /// <summary>A run showed it wrong. It stays as the record of a dead end.</summary>
    RuledOut,
}
