using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Recordings;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BowlBuster.Sweeps;

/// <summary>
/// Everything a sweep found in one target: what a chain from each origin does there, at each length and on each phase.
/// </summary>
/// <param name="Header">What was swept, and what it was computed from.</param>
/// <param name="Rulings">Each ruling any landing has, once, as <see cref="StoredRuling.ToJson"/> writes it.</param>
/// <param name="Landings">
/// The landings of each of the header's origins, in the same order. An origin's are ordered by length from 1 and then by
/// phase from the first, and are <see langword="null"/> where the chain has no landing.
/// </param>
public sealed record SweptTarget(SweepHeader Header, IReadOnlyList<string> Rulings, IReadOnlyList<IReadOnlyList<StoredLanding?>> Landings);

/// <summary>
/// What a swept target's file holds.
/// </summary>
/// <param name="Version">The version of the file's format.</param>
/// <param name="Target">The target.</param>
/// <param name="Basis">What every landing in it was computed from.</param>
/// <param name="TargetLoads">The target's recorded loads, as <see cref="SweepInputs.Loads"/> identifies them.</param>
/// <param name="Origins">The origins swept.</param>
public sealed record SweepHeader(int Version, LoadKey Target, SweepBasis Basis, string TargetLoads, IReadOnlyList<SweptOrigin> Origins);

/// <summary>
/// What every landing of a sweep was computed from, besides the recordings.
/// </summary>
/// <param name="Rules">The catalog's <see cref="Catalog.RuleCatalog.MatchHash"/>.</param>
/// <param name="Code">The <see cref="SweepInputs.Build"/>.</param>
/// <param name="Disc">The disc, as <see cref="SweepInputs.Disc"/> identifies it.</param>
public sealed record SweepBasis(string Rules, string Code, string Disc)
{
    /// <summary>
    /// What is no longer as it was of the rules and the code.
    /// </summary>
    internal IEnumerable<SweepChange> ChangesIn(string rules, string code)
    {
        if (Rules != rules) yield return SweepChange.Rules;
        if (Code != code) yield return SweepChange.Code;
    }
}

/// <summary>
/// An origin swept into a target.
/// </summary>
/// <param name="Origin">The origin.</param>
/// <param name="MaxLoads">The most loads from the origin to the target that were swept: the greatest <see cref="Chain.K"/>.</param>
/// <param name="Loads">The origin's recorded loads, as <see cref="SweepInputs.Loads"/> identifies them.</param>
public sealed record SweptOrigin(LoadKey Origin, int MaxLoads, string Loads);

/// <summary>
/// A landing as a sweep stores it.
/// </summary>
/// <param name="Sphere">The stale pointer's simulated address.</param>
/// <param name="Rulings">The indices of its rulings in <see cref="SweptTarget.Rulings"/>, in the order of <see cref="StoredRuling.Of(LandingClassification, Platforms.PlatformProfile)"/>.</param>
public sealed record StoredLanding(uint Sphere, IReadOnlyList<int> Rulings);

/// <summary>
/// Reads and writes the file of a <see cref="SweptTarget"/>: a zip of the header, the rulings as a line of JSON each, and
/// each origin's landings as numbers.
/// </summary>
public static class SweepFile
{
    /// <summary>
    /// The version of the format this build writes and reads.
    /// </summary>
    public const int FormatVersion = 2;

    private const string HeaderEntry = "header.json";
    private const string RulingsEntry = "rulings.jsonl";

    private static readonly JsonSerializerOptions Options = new(LandingResult.JsonOptions) { Converters = { new LoadKeyConverter() } };

    /// <summary>
    /// Names a target's file.
    /// </summary>
    /// <param name="folder">The folder the sweep is stored in.</param>
    /// <param name="target">The target.</param>
    /// <returns>The file's path.</returns>
    public static string PathOf(string folder, LoadKey target)
    {
        string name = target.Costumes.IsEmpty ? target.Scene : $"{target.Scene}-{target.Costumes}";
        return Path.Combine(folder, $"{string.Concat(name.Select(static letter => char.IsAsciiLetterOrDigit(letter) ? letter : '-'))}.bbsweep");
    }

    /// <summary>
    /// Finds the files of a stored sweep.
    /// </summary>
    /// <param name="folder">The folder the sweep is stored in.</param>
    /// <returns>Their paths, in order.</returns>
    public static IEnumerable<string> AllIn(string folder) => Directory.EnumerateFiles(folder, "*.bbsweep").Order(StringComparer.Ordinal);

    /// <summary>
    /// Writes a target's file, replacing the one there once the new one is complete.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="swept">What to write.</param>
    public static void Write(string path, SweptTarget swept)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(swept);

        string partial = $"{path}.partial";
        using (ZipArchive zip = new(File.Create(partial), ZipArchiveMode.Create))
        {
            using (Stream header = zip.CreateEntry(HeaderEntry).Open()) JsonSerializer.Serialize(header, swept.Header, Options);

            using (StreamWriter rulings = new(zip.CreateEntry(RulingsEntry).Open()))
                foreach (string ruling in swept.Rulings) rulings.Write($"{ruling}\n");

            foreach ((int index, IReadOnlyList<StoredLanding?> landings) in swept.Landings.Index())
            {
                using BinaryWriter rows = new(new BufferedStream(zip.CreateEntry(RowsEntry(index)).Open()));
                foreach (StoredLanding? landing in landings) WriteRow(rows, landing);
            }
        }

        File.Move(partial, path, overwrite: true);
    }

    /// <summary>
    /// Reads what a file holds, without its landings.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The header.</returns>
    /// <exception cref="InvalidDataException">The file isn't a sweep's, or is in another version of the format.</exception>
    public static SweepHeader ReadHeader(string path)
    {
        using ZipArchive zip = ZipFile.OpenRead(path);
        return ReadHeader(zip);
    }

    /// <summary>
    /// Reads a file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>What was swept.</returns>
    /// <exception cref="InvalidDataException">The file isn't a sweep's, or is in another version of the format.</exception>
    public static SweptTarget Read(string path)
    {
        using ZipArchive zip = ZipFile.OpenRead(path);
        SweepHeader header = ReadHeader(zip);

        List<string> rulings = [];
        using (StreamReader reader = new(Open(zip, RulingsEntry)))
            while (reader.ReadLine() is { } ruling) rulings.Add(ruling);

        return new SweptTarget(header, rulings, [.. header.Origins.Index().Select(origin => ReadRows(zip, origin.Index, 4 * origin.Item.MaxLoads))]);
    }

    private static string RowsEntry(int origin) => $"rows/{origin}.bin";

    private static Stream Open(ZipArchive zip, string entry) => zip.GetEntry(entry)?.Open() ?? throw new InvalidDataException($"The file has no {entry}.");

    private static SweepHeader ReadHeader(ZipArchive zip)
    {
        using Stream stream = Open(zip, HeaderEntry);
        try
        {
            using JsonDocument json = JsonDocument.Parse(stream);
            return json.RootElement.GetProperty("version").GetInt32() is FormatVersion
                ? json.Deserialize<SweepHeader>(Options)!
                : throw new InvalidDataException("The file is in another version of the format.");
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException($"The file's header can't be read: {exception.Message}", exception);
        }
    }

    private static StoredLanding?[] ReadRows(ZipArchive zip, int origin, int count)
    {
        using BinaryReader rows = new(new BufferedStream(Open(zip, RowsEntry(origin))));
        try
        {
            StoredLanding?[] landings = new StoredLanding?[count];
            for (int index = 0; index < count; index++) landings[index] = ReadRow(rows);
            return landings;
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("The file ends before its last landing.", exception);
        }
    }

    /// <remarks>
    /// A row is its number of rulings, the sphere's address and each ruling's index. Every landing has a ruling for its
    /// render path, so a row of none is a chain with no landing, and ends there.
    /// </remarks>
    private static void WriteRow(BinaryWriter rows, StoredLanding? landing)
    {
        rows.Write7BitEncodedInt(landing?.Rulings.Count ?? 0);
        if (landing is null) return;

        rows.Write(landing.Sphere);
        foreach (int ruling in landing.Rulings) rows.Write7BitEncodedInt(ruling);
    }

    private static StoredLanding? ReadRow(BinaryReader rows)
    {
        int count = rows.Read7BitEncodedInt();
        if (count is 0) return null;

        uint sphere = rows.ReadUInt32();
        int[] rulings = new int[count];
        for (int index = 0; index < count; index++) rulings[index] = rows.Read7BitEncodedInt();
        return new StoredLanding(sphere, rulings);
    }

    private sealed class LoadKeyConverter : JsonConverter<LoadKey>
    {
        public override LoadKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            JsonElement key = JsonElement.ParseValue(ref reader);
            return new LoadKey(key.GetProperty("scene").GetString()!, new Costumes(key.GetProperty("spongebob").GetString(), key.GetProperty("patrick").GetString()));
        }

        public override void Write(Utf8JsonWriter writer, LoadKey value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("scene", value.Scene);
            writer.WriteString("spongebob", value.Costumes.Spongebob);
            writer.WriteString("patrick", value.Costumes.Patrick);
            writer.WriteEndObject();
        }
    }
}
