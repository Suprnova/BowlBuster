using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using EvilHop;
using EvilHop.Assets;
using EvilHop.Common;

namespace BowlBuster.Discs;

/// <summary>
/// The archive layers of an extracted disc, as the game maps them into heap blocks.
/// </summary>
/// <remarks>
/// A layer is named as a recording names it: the archive's file name relative to the disc's root, with <c>\</c> between
/// folders and without the <c>.HIP</c> extension (a <c>.HOP</c> keeps its own), and the layer's index in the archive. The
/// names resolve ignoring case, since the disc mixes it. An archive that doesn't resolve is absent, not an error.
/// <para>
/// A block is a layer's only when its size is the layer image's length rounded up to
/// <see cref="PlatformProfile.LayerRounding"/>. An asset directory comes from the same allocator, so a block that doesn't
/// match has no answer.
/// </para>
/// <para>
/// Threads can share one, which reads and keeps each archive once for all of them.
/// </para>
/// </remarks>
/// <param name="root">The extracted disc's root directory.</param>
/// <param name="profile">The platform whose build the disc holds.</param>
public sealed class DiscLayers(string root, PlatformProfile profile) : ILayerSource
{
    private const string HipExtension = ".HIP";
    private const string Padding = nameof(Padding);

    private readonly Platform platform = AssetFormat.PlatformOf(profile);

    private readonly Lock reading = new();
    private readonly Dictionary<string, AssetView?> views = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<AssetRef>?> directories = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public bool TryRead(LayerId layer, uint blockSize, uint offset, Span<byte> destination)
    {
        if (Match(layer, blockSize) is not { Image: var image } || offset + (uint)destination.Length > (uint)image.Length) return false;

        image.Span.Slice((int)offset, destination.Length).CopyTo(destination);
        return true;
    }

    /// <inheritdoc/>
    public RegionName? Name(LayerId layer, uint blockSize, uint offset)
    {
        using Lock.Scope scope = reading.EnterScope();

        if (offset >= blockSize || Match(layer, blockSize) is not { Layout: { Entries.Count: > 0 } layout }) return null;

        if (layout.Locate(offset) is not { } location)
            return new LayerSlackName(layer, RefOf(((AssetEntry)layout.Entries[^1]).Asset), offset - layout.Length);

        if (location.Asset is not { } asset)
            return new LayerPaddingName(layer, RefOf(location.Previous!.Asset), RefOf(location.Next!.Asset), location.OffsetInEntry);

        var field = ViewOf(layer.Archive)!.Describe(asset).Locate(location.OffsetInEntry) is { Field: var entry } ? FieldOf(entry) : null;
        return new LayerAssetName(layer, RefOf(asset), location.OffsetInEntry, field);
    }

    /// <inheritdoc/>
    public AssetRef? FindAsset(IReadOnlyList<string> archives, uint id)
    {
        ArgumentNullException.ThrowIfNull(archives);
        using Lock.Scope scope = reading.EnterScope();

        return archives
            .Select(archive => ViewOf(archive)?.Index.Find(new AssetId(id)))
            .OfType<Asset>()
            .Select(static asset => (AssetRef?)RefOf(asset))
            .FirstOrDefault();
    }

    /// <inheritdoc/>
    public IReadOnlyList<AssetRef>? DirectoryOf(string archive)
    {
        using Lock.Scope scope = reading.EnterScope();

        if (directories.TryGetValue(archive, out var known)) return known;

        return directories[archive] = ViewOf(archive) is { } view
            ? [.. view.Layers.SelectMany(static layer => layer.Assets).OrderBy(static asset => asset.Id.Value).Select(RefOf)]
            : null;
    }

    private static AssetRef RefOf(Asset asset) => new(asset.Id.Value, asset.Name, asset.GetType());

    /// <summary>
    /// The field an entry of a field map names: a member, or a codec's padding. A read EvilHop hasn't named, the bytes a
    /// codec passes over or leaves, and a payload's bytes name none.
    /// </summary>
    private static LiveField? FieldOf(FieldEntry entry) => entry.Path.Split('.')[^1] switch
    {
        FieldMap.Unnamed => null,
        Padding => new LiveField(entry.Path, entry.Offset, entry.Size, ValueKind.Bytes),
        _ when entry.Surface is FieldSurface.Unmodeled => null,
        _ => new LiveField(entry.Path, entry.Offset, entry.Size, ValueKinds.From(entry)) { Values = entry.EnumType },
    };

    /// <summary>
    /// The layer a block of <paramref name="blockSize"/> holds, when the disc has it and the size matches.
    /// </summary>
    internal (ReadOnlyMemory<byte> Image, LayerLayout Layout)? Match(LayerId layer, uint blockSize)
    {
        using Lock.Scope scope = reading.EnterScope();

        if (ViewOf(layer.Archive) is not { } view || layer.Layer < 0 || layer.Layer >= view.Layers.Count) return null;

        var image = view.GetLayerImage(layer.Layer);
        return RoundUp((uint)image.Length, profile.LayerRounding) == blockSize ? (image, view.GetLayout(layer.Layer)) : null;
    }

    private AssetView? ViewOf(string archive)
    {
        if (views.TryGetValue(archive, out var known)) return known;

        AssetView? view = null;
        if (Resolve(archive) is { } path)
        {
            using var stream = File.OpenRead(path);
            view = Archive.Load(stream, GameVersion.TSSM, platform).ReadAssets();
        }
        return views[archive] = view;
    }

    private string? Resolve(string archive)
    {
        string[] segments = archive.Split('\\');
        if (!Path.HasExtension(segments[^1])) segments[^1] += HipExtension;

        string? path = root;
        foreach (string segment in segments)
            path = path is not null && Directory.Exists(path) ? EntryNamed(path, segment) : null;
        return path is not null && File.Exists(path) ? path : null;
    }

    private static string? EntryNamed(string directory, string name) =>
        Directory.EnumerateFileSystemEntries(directory)
            .FirstOrDefault(entry => string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase));

    private static uint RoundUp(uint length, uint multiple) => (length + multiple - 1) / multiple * multiple;
}
