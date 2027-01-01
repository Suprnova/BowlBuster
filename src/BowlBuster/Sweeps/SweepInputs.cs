using BowlBuster.Recordings;
using BowlBuster.Simulation;
using EvilHop;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BowlBuster.Sweeps;

/// <summary>
/// Identifies what a swept landing was computed from, so a stored one is known to be stale when any of it changes. The
/// catalog's part is <see cref="Catalog.RuleCatalog.MatchHash"/>.
/// </summary>
/// <remarks>
/// Every identity is a SHA-256 or is made of them, as lower-case hexadecimal.
/// </remarks>
public static class SweepInputs
{
    private static readonly string[] ArchiveExtensions = [".HIP", ".HOP"];

    /// <summary>
    /// The code that simulates and classifies: this library and EvilHop. It changes with any change to either, and
    /// between build configurations, but not when the same source is built again.
    /// </summary>
    public static string Build { get; } = HashOf([typeof(SweepInputs).Module.ModuleVersionId.ToString(), typeof(Archive).Module.ModuleVersionId.ToString()]);

    /// <summary>
    /// Identifies an extracted disc by its archives' paths and contents. Paths are compared ignoring case, as the game
    /// resolves them.
    /// </summary>
    /// <param name="root">The extracted disc's root directory.</param>
    /// <returns>The disc's identity.</returns>
    /// <exception cref="DirectoryNotFoundException">There is no such directory.</exception>
    public static string Disc(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        return HashOf(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(static path => ArchiveExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .AsParallel()
            .Select(path => $"{Path.GetRelativePath(root, path).Replace('\\', '/').ToUpperInvariant()} {HashOfFile(path)}")
            .AsEnumerable()
            .Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Identifies the recorded loads a simulation picks from for a key. Recordings are immutable, so a load is
    /// identified by its recording and its place in it.
    /// </summary>
    /// <param name="library">The recordings.</param>
    /// <param name="key">The key.</param>
    /// <returns>The loads' identity, which changes when a recording of the key is added or removed.</returns>
    public static string Loads(RecordingLibrary library, LoadKey key)
    {
        ArgumentNullException.ThrowIfNull(library);

        return HashOf(library.Find(key).Select(static source =>
            string.Create(CultureInfo.InvariantCulture, $"{source.Number.Value} {source.Segment} {source.RecordingId}")));
    }

    private static string HashOfFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static string HashOf(IEnumerable<string> lines) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
}
