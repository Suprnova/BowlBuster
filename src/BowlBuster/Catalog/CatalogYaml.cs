using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BowlBuster.Catalog;

/// <summary>
/// Reads a catalog file's YAML into the shape it is written in: camel-case keys, no unknown key and no key written twice.
/// </summary>
internal static class CatalogYaml
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    public static T Read<T>(TextReader reader, string source) where T : class, new()
    {
        try
        {
            return Deserializer.Deserialize<T?>(reader) ?? new();
        }
        catch (YamlException exception)
        {
            throw new CatalogException(source, [$"Line {exception.Start.Line}, column {exception.Start.Column}: {(exception.InnerException ?? exception).Message}"]);
        }
    }
}
