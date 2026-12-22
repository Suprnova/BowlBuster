using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BowlBuster.Classification;

/// <summary>
/// The JSON form of a <see cref="LandingResult"/>.
/// </summary>
internal static class ResultJson
{
    public static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower), new AddressConverter(), new UnknownKeyConverter() },
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

/// <summary>
/// Writes a number as a <c>0x</c> string of at least <paramref name="digits"/> digits.
/// </summary>
internal abstract class HexConverter(int digits) : JsonConverter<uint>
{
    private const string Prefix = "0x";

    private readonly string format = string.Create(CultureInfo.InvariantCulture, $"X{digits}");

    public override uint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType is JsonTokenType.String
        && reader.GetString() is { } text
        && text.StartsWith(Prefix, StringComparison.Ordinal)
        && uint.TryParse(text.AsSpan(Prefix.Length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value)
            ? value
            : throw new JsonException("Expected a 32-bit number as a 0x string.");

    public override void Write(Utf8JsonWriter writer, uint value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Prefix + value.ToString(format, CultureInfo.InvariantCulture));
}

/// <summary>Writes an address or an asset ID at its full width.</summary>
internal sealed class AddressConverter() : HexConverter(8);

/// <summary>Writes an offset without leading zeros.</summary>
internal sealed class OffsetConverter() : HexConverter(1);

/// <summary>
/// Writes an <see cref="UnknownKey"/> as its own properties, which tell the kinds of key apart.
/// </summary>
internal sealed class UnknownKeyConverter : JsonConverter<UnknownKey>
{
    public override UnknownKey? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        JsonElement key = JsonElement.ParseValue(ref reader);
        bool Has(string property) => key.TryGetProperty(property, out _);

        return Has("region") ? key.Deserialize<FieldKey>(options)
            : Has("caller") ? key.Deserialize<CallerKey>(options)
            : Has("outcome") ? key.Deserialize<OutcomeKey>(options)
            : Has("predicate") ? key.Deserialize<PredicateKey>(options)
            : throw new JsonException("Expected the key of an unknown.");
    }

    public override void Write(Utf8JsonWriter writer, UnknownKey value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, value.GetType(), options);
}
