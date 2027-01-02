using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Discs;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Simulation;
using BowlBuster.Sweeps;
using System.CommandLine;
using System.CommandLine.Parsing;

namespace BowlBuster.Cli;

/// <summary>
/// What the commands over the stored sweep share: its folder, and everything it is computed from.
/// </summary>
internal sealed class SweepOptions
{
    /// <summary>The environment variable naming the sweep's folder when <c>--cache</c> doesn't.</summary>
    public const string CacheVariable = "BOWL_CACHE";

    private readonly Option<DirectoryInfo?> cache = new("--cache") { Description = $"The folder the sweep is stored in; else {CacheVariable}." };

    public Option<DirectoryInfo?> Recordings { get; } = RecordingInputs.RecordingsOption();

    public Option<DirectoryInfo?> Disc { get; } = RecordingInputs.DiscOption("to name assets from");

    public Option<DirectoryInfo> Catalog { get; } = CatalogCommand.CatalogOption();

    public void AddTo(Command command)
    {
        command.Options.Add(cache);
        command.Options.Add(Recordings);
        command.Options.Add(Disc);
        command.Options.Add(Catalog);
    }

    /// <summary>
    /// Whether the command line names the sweep's folder.
    /// </summary>
    public bool NamesCache(CommandResult result) => result.GetResult(cache) is not null;

    /// <summary>
    /// Reads everything and uses the sweep.
    /// </summary>
    /// <param name="parsed">The command line.</param>
    /// <param name="error">Where problems go.</param>
    /// <param name="use">Uses the sweep, and gives the exit code.</param>
    /// <returns>The exit code.</returns>
    public int WithSweep(ParseResult parsed, TextWriter error, Func<SweepInputsRead, int> use) =>
        CatalogCommand.WithCatalog(parsed.GetRequiredValue(Catalog), error, rules =>
        {
            if ((parsed.GetValue(cache) ?? RecordingInputs.Named(CacheVariable)) is not { } folder)
            {
                error.WriteLine($"Name the sweep's folder with --cache or {CacheVariable}.");
                return CommandLineApp.Usage;
            }

            if (RecordingInputs.Disc(parsed.GetValue(Disc)) is not { } root)
            {
                error.WriteLine($"Name the extracted disc with --disc or {RecordingInputs.DiscVariable}.");
                return CommandLineApp.Usage;
            }

            if (!folder.Exists)
            {
                error.WriteLine($"{folder.FullName} isn't a directory. Create it first.");
                return CommandLineApp.Unreadable;
            }

            return RecordingInputs.WithFolder(parsed.GetValue(Recordings), root, rules.Vocabulary, error, (recorded, from) =>
            {
                PlatformProfile profile = PlatformProfile.XboxNtscU;
                DiscLayers layers = new(root.FullName, profile);
                ChainSimulator Simulator() => new(profile, recorded.Library, recorded, layers);
                Classifier classifier = new(rules, profile);
                SweepBasis basis = new(rules.MatchHash, SweepInputs.Build, SweepInputs.Disc(root.FullName));

                return use(new(new Sweep(profile, recorded.Library, Simulator, classifier, basis, folder.FullName), rules, recorded, Simulator, classifier, folder, output =>
                {
                    RunInputs.Write(rules, recorded, from, root, output);
                    output.WriteLine($"cache       {folder.FullName}");
                }));
            });
        });

    /// <summary>
    /// Finds the recorded loads of levels written as a list.
    /// </summary>
    /// <param name="levels">The levels, separated by commas, or <see langword="null"/> for every load.</param>
    /// <param name="recorded">The loads to choose from.</param>
    /// <param name="vocabulary">The levels' names.</param>
    /// <param name="role">What the loads are, completing "Not recorded as ...".</param>
    /// <param name="error">Where problems go.</param>
    /// <returns>The loads, in every recorded costume, or <see langword="null"/> after saying on <paramref name="error"/> which level has none.</returns>
    public static IReadOnlyList<LoadKey>? Chosen(string? levels, IReadOnlyList<LoadKey> recorded, Vocabulary vocabulary, string role, TextWriter error)
    {
        string[] names = levels?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (names is []) return recorded;

        string[] refused = [.. names.Where(name => recorded.All(key => key.Scene != vocabulary.SceneOf(name)))];
        if (refused is [])
        {
            HashSet<string> scenes = [.. names.Select(vocabulary.SceneOf)];
            return [.. recorded.Where(key => scenes.Contains(key.Scene))];
        }

        error.WriteLine($"Not recorded as {role}: {string.Join(", ", refused)}.");
        return null;
    }
}

/// <summary>
/// The stored sweep and everything read to use it.
/// </summary>
/// <param name="Sweep">The sweep.</param>
/// <param name="Rules">The catalog.</param>
/// <param name="Recorded">The recordings.</param>
/// <param name="Simulator">Makes a simulator over them.</param>
/// <param name="Classifier">Classifies by <paramref name="Rules"/>.</param>
/// <param name="Folder">The folder the sweep is stored in.</param>
/// <param name="Describe">Prints what was read.</param>
internal sealed record SweepInputsRead(
    Sweep Sweep, RuleCatalog Rules, RecordingFolder Recorded, Func<ChainSimulator> Simulator, Classifier Classifier, DirectoryInfo Folder, Action<TextWriter> Describe)
{
    /// <summary>
    /// The sweep as its files alone give it.
    /// </summary>
    public StoredSweep Stored { get; } = new(Folder.FullName, Rules);
}
