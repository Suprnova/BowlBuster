using System.Diagnostics.CodeAnalysis;

namespace BowlBuster.Catalog;

/// <summary>
/// The catalog could not be loaded: one or more of its files, or the catalog as a whole, has problems.
/// </summary>
/// <param name="files">Every file with problems, each with all of its problems.</param>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "An exception without the files and their problems would say nothing.")]
public sealed class CatalogLoadException(IReadOnlyList<CatalogException> files)
    : Exception(string.Join(Environment.NewLine, (files ?? throw new ArgumentNullException(nameof(files))).Select(static file => file.Message)))
{
    /// <summary>
    /// Every file with problems, each with all of its problems.
    /// </summary>
    public IReadOnlyList<CatalogException> Files { get; } = files;
}
