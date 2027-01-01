using BowlBuster.Catalog;
using BowlBuster.Classification;
using BowlBuster.Discs;
using BowlBuster.Platforms;
using BowlBuster.Simulation;
using BowlBuster.Sweeps;
using System.CommandLine;

namespace BowlBuster.Cli;

/// <summary>
/// What the commands over the stored sweep share: its folder, and everything it is computed from.
/// </summary>
internal sealed class SweepOptions
{
    /// <summary>The environment variable naming the sweep's folder when <c>--cache</c> doesn't.</summary>
    public const string CacheVariable = "BOWL_CACHE";

    private readonly Option<DirectoryInfo?> cache = new("--cache") { Description = $"The folder the sweep is stored in; else {CacheVariable}." };
    private readonly Option<DirectoryInfo?> recordings = RecordingInputs.RecordingsOption();
    private readonly Option<DirectoryInfo?> disc = RecordingInputs.DiscOption("to name assets from");
    private readonly Option<DirectoryInfo> catalog = CatalogCommand.CatalogOption();

    public void AddTo(Command command)
    {
        command.Options.Add(cache);
        command.Options.Add(recordings);
        command.Options.Add(disc);
        command.Options.Add(catalog);
    }

    /// <summary>
    /// Reads everything and uses the sweep.
    /// </summary>
    /// <param name="parsed">The command line.</param>
    /// <param name="error">Where problems go.</param>
    /// <param name="use">Uses the sweep, given the means to print what it is computed from, and gives the exit code.</param>
    /// <returns>The exit code.</returns>
    public int WithSweep(ParseResult parsed, TextWriter error, Func<Sweep, RuleCatalog, Action<TextWriter>, int> use) =>
        CatalogCommand.WithCatalog(parsed.GetRequiredValue(catalog), error, rules =>
        {
            if ((parsed.GetValue(cache) ?? RecordingInputs.Named(CacheVariable)) is not { } folder)
            {
                error.WriteLine($"Name the sweep's folder with --cache or {CacheVariable}.");
                return CommandLineApp.Usage;
            }

            if (RecordingInputs.Disc(parsed.GetValue(disc)) is not { } root)
            {
                error.WriteLine($"Name the extracted disc with --disc or {RecordingInputs.DiscVariable}.");
                return CommandLineApp.Usage;
            }

            if (!folder.Exists)
            {
                error.WriteLine($"{folder.FullName} isn't a directory. Create it first.");
                return CommandLineApp.Unreadable;
            }

            return RecordingInputs.WithFolder(parsed.GetValue(recordings), root, rules.Vocabulary, error, (recorded, from) =>
            {
                PlatformProfile profile = PlatformProfile.XboxNtscU;
                DiscLayers layers = new(root.FullName, profile);
                Sweep sweep = new(
                    profile,
                    recorded.Library,
                    () => new ChainSimulator(profile, recorded.Library, recorded, layers),
                    new Classifier(rules, profile),
                    new SweepBasis(rules.MatchHash, SweepInputs.Build, SweepInputs.Disc(root.FullName)),
                    folder.FullName);

                return use(sweep, rules, output =>
                {
                    RunInputs.Write(rules, recorded, from, root, output);
                    output.WriteLine($"cache       {folder.FullName}");
                });
            });
        });
}
