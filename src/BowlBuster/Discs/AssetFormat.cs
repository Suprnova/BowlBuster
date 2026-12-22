using BowlBuster.Platforms;
using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;

namespace BowlBuster.Discs;

/// <summary>
/// The archive format of a platform's build, as EvilHop reads it.
/// </summary>
internal static class AssetFormat
{
    /// <summary>
    /// The EvilHop platform of a profile.
    /// </summary>
    public static Platform PlatformOf(PlatformProfile profile) => profile.Platform switch
    {
        "xbox" => Platform.Xbox,
        _ => throw new ArgumentException($"There is no EvilHop platform for '{profile.Platform}'.", nameof(profile)),
    };

    /// <summary>
    /// The EvilHop format of a profile's archives.
    /// </summary>
    public static FormatProfile Of(PlatformProfile profile) => Serializer.Create(GameVersion.TSSM, PlatformOf(profile)).Profile;

    /// <summary>
    /// The names of an asset class and the classes it derives from, below <see cref="Asset"/>, most general first.
    /// </summary>
    public static IReadOnlyList<string> ChainOf(Type? assetClass) =>
        assetClass is null || assetClass == typeof(Asset) ? [] : [.. ChainOf(assetClass.BaseType), assetClass.Name];
}
