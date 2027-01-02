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

    /// <summary>The sweep's folder beside the program, used when nothing else names one.</summary>
    public const string FolderName = "sweep";

    private readonly Option<DirectoryInfo?> cache = new("--cache") { Description = $"The folder the sweep is stored in; else {CacheVariable}, or the folder \"{FolderName}\" beside the program." };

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
            if (Folder(parsed, error) is not { } folder) return CommandLineApp.Usage;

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
    /// Reads the sweep and uses it, with the recordings and the disc when recordings are named and by itself when not.
    /// </summary>
    /// <param name="parsed">The command line.</param>
    /// <param name="error">Where problems go.</param>
    /// <param name="use">Uses the sweep, and gives the exit code.</param>
    /// <returns>The exit code.</returns>
    public int WithStored(ParseResult parsed, TextWriter error, Func<StoredInputs, int> use) => RecordingInputs.Recordings(parsed.GetValue(Recordings)) is not null
        ? WithSweep(parsed, error, read => use(new StoredInputs(new StoredSweep(read.Folder.FullName, read.Rules), read.Rules, read.Folder, read)))
        : CatalogCommand.WithCatalog(parsed.GetRequiredValue(Catalog), error, rules =>
        {
            if (Folder(parsed, error) is not { } folder) return CommandLineApp.Usage;

            if (!folder.Exists)
            {
                error.WriteLine($"{folder.FullName} isn't a directory.");
                return CommandLineApp.Unreadable;
            }

            StoredInputs read = new(new StoredSweep(folder.FullName, rules), rules, folder, null);
            if (read.Stored.Files is not []) return use(read);

            error.WriteLine($"{folder.FullName} holds no sweep.");
            return CommandLineApp.Rejected;
        });

    /// <summary>
    /// Says that an option can't be used without recordings.
    /// </summary>
    /// <returns>The exit code.</returns>
    public static int NeedsRecordings(string option, TextWriter error)
    {
        error.WriteLine($"{option} needs recordings: name their folder with --recordings or {RecordingInputs.RecordingsVariable}.");
        return CommandLineApp.Usage;
    }

    private DirectoryInfo? Folder(ParseResult parsed, TextWriter error)
    {
        DirectoryInfo? folder = parsed.GetValue(cache) ?? RecordingInputs.Named(CacheVariable) ?? RecordingInputs.Beside(FolderName);
        if (folder is null) error.WriteLine($"Name the sweep's folder with --cache or {CacheVariable}.");
        return folder;
    }

    /// <summary>
    /// Finds the loads of levels written as a list.
    /// </summary>
    /// <param name="levels">The levels, separated by commas, or <see langword="null"/> for every load.</param>
    /// <param name="recorded">The loads to choose from.</param>
    /// <param name="vocabulary">The levels' names.</param>
    /// <param name="role">What the loads are, completing "Not ...", as <c>recorded as an origin</c>.</param>
    /// <param name="error">Where problems go.</param>
    /// <returns>The loads, in every costume there is, or <see langword="null"/> after saying on <paramref name="error"/> which level has none.</returns>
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

        error.WriteLine($"Not {role}: {string.Join(", ", refused)}.");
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
    Sweep Sweep, RuleCatalog Rules, RecordingFolder Recorded, Func<ChainSimulator> Simulator, Classifier Classifier, DirectoryInfo Folder, Action<TextWriter> Describe);

/// <summary>
/// The stored sweep, and what it was made from when that is there too.
/// </summary>
/// <param name="Stored">The sweep as its files alone give it.</param>
/// <param name="Rules">The catalog.</param>
/// <param name="Folder">The folder the sweep is stored in.</param>
/// <param name="Recorded">The recordings, the disc and the sweep over them, or <see langword="null"/> when no recordings are named.</param>
internal sealed record StoredInputs(StoredSweep Stored, RuleCatalog Rules, DirectoryInfo Folder, SweepInputsRead? Recorded)
{
    /// <summary>
    /// The loads a chain can start from: every one recorded, or else every one swept.
    /// </summary>
    public IReadOnlyList<LoadKey> Origins => field ??= Recorded?.Sweep.Origins ?? [.. Headers.SelectMany(static header => header.Origins).Select(static origin => origin.Origin).Distinct()];

    /// <summary>
    /// The loads with a landing: every one recorded, or else every one swept.
    /// </summary>
    public IReadOnlyList<LoadKey> Targets => field ??= Recorded?.Sweep.Targets ?? [.. Headers.Select(static header => header.Target)];

    private IEnumerable<SweepHeader> Headers => Stored.Files.Select(static file => file.Header).OfType<SweepHeader>();

    /// <summary>
    /// What is stored for a target, and how much of it still holds as far as can be told.
    /// </summary>
    public SweepStatus Status(LoadKey target) => Recorded is { } recorded
        ? recorded.Sweep.Status(target)
        : Stored.Files.Where(file => file.Header?.Target == target).Select(static file => new SweepStatus(file.Header!.Target, file.Header, file.Changes, file.Changes is [] ? file.Header.Origins : [])).First();

    /// <summary>
    /// What of a question the sweep doesn't hold, or holds stale.
    /// </summary>
    public IReadOnlyList<string> Lacking(IReadOnlyList<SweepStatus> statuses, IReadOnlyList<LoadKey> origins, int? maxLoads) =>
    [
        .. Recorded is null ? Stored.Files.Where(static file => file.Header is null).Select(static file => $"{Path.GetFileName(file.Path)}: {CacheCommand.Describe(SweepChange.Format)}.") : [],
        .. CacheCommand.Lacking(statuses, origins, maxLoads),
    ];

    /// <summary>
    /// What to do about a sweep that lacks something.
    /// </summary>
    public string Remedy => Recorded is null ? "Use a sweep made by this version of BowlBuster" : "Run sweep first";

    /// <summary>
    /// Prints what was read.
    /// </summary>
    public void Describe(TextWriter output)
    {
        if (Recorded is { } recorded)
        {
            recorded.Describe(output);
            return;
        }

        output.WriteLine($"catalog     {Rules.Hash}");
        output.WriteLine("recordings  none, so landings print as they were stored");
        output.WriteLine($"cache       {Folder.FullName}, by rules {string.Join(", ", Headers.Select(static header => header.Basis.Rules).Distinct())}");
    }
}
