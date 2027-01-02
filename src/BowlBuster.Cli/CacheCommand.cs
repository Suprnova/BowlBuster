using BowlBuster.Chains;
using BowlBuster.Recordings;
using BowlBuster.Sweeps;
using System.CommandLine;

namespace BowlBuster.Cli;

/// <summary>
/// <c>bowlbuster cache</c>: says what the stored sweep holds.
/// </summary>
internal static class CacheCommand
{
    /// <summary>The most targets a problem names before it only counts them.</summary>
    private const int MostNamed = 5;

    public static Command Build(TextWriter output, TextWriter error)
    {
        SweepOptions inputs = new();
        Command status = new("status", "List what is stored for each recorded target, and what has made any of it stale.");
        inputs.AddTo(status);
        status.SetAction(parsed => inputs.WithSweep(parsed, error, read =>
        {
            Sweep sweep = read.Sweep;
            read.Describe(output);
            int width = Width(sweep.Targets);
            foreach (LoadKey target in sweep.Targets) output.WriteLine($"{Name(target).PadRight(width)} {Describe(sweep.Status(target), sweep.Origins.Count)}");
            return CommandLineApp.Success;
        }));

        return new Command("cache", "Work with the stored sweep.") { status };
    }

    public static string Name(LoadKey key) => new LevelStep(key.Scene, key.Costumes).ToString();

    /// <summary>
    /// The width that lines targets up with each other and with what a command prints before them.
    /// </summary>
    public static int Width(IReadOnlyList<LoadKey> targets) => Math.Max(11, targets.Select(static target => Name(target).Length).DefaultIfEmpty().Max());

    /// <summary>
    /// What of a question the sweep doesn't hold, or holds stale, each with the targets it is true of.
    /// </summary>
    public static IEnumerable<string> Lacking(IReadOnlyList<SweepStatus> stored, IReadOnlyList<LoadKey> origins, int? maxLoads)
    {
        HashSet<LoadKey> wanted = [.. origins];
        return stored
            .SelectMany(status => Problems(status).Select(problem => (Problem: problem, status.Target)))
            .GroupBy(static pair => pair.Problem, static pair => Name(pair.Target))
            .Select(static group => $"{(group.Count() > MostNamed ? $"{group.Count()} targets" : string.Join(", ", group))}: {group.Key}.");

        IEnumerable<string> Problems(SweepStatus status)
        {
            if (status.Changes is not []) return status.Changes.Select(Describe);
            if (status.Stored is null) return ["not swept"];

            SweptOrigin[] current = [.. status.Current.Where(origin => wanted.Contains(origin.Origin))];
            int shallow = current.Count(origin => origin.MaxLoads < maxLoads);
            return
            [
                .. current.Length < wanted.Count ? [$"{wanted.Count - current.Length} origin(s) not swept since they were recorded"] : Array.Empty<string>(),
                .. shallow > 0 ? [$"{shallow} origin(s) not swept as far as {maxLoads} load(s)"] : Array.Empty<string>(),
            ];
        }
    }

    private static string Describe(SweepStatus status, int recorded) => status switch
    {
        { Changes: not [] } => $"stale: {string.Join(", ", status.Changes.Select(Describe))}",
        { Stored: null } => "not swept",
        { Current: [] } => "stale: every origin's recordings changed",
        { Current: var current, Stored: var stored } =>
            $"{current.Count} of {recorded} origin(s), up to {Depth(current)} load(s){(stored.Origins.Count - current.Count is > 0 and var stale ? $"; {stale} stale" : "")}",
    };

    private static string Depth(IReadOnlyList<SweptOrigin> origins) => (origins.Min(static origin => origin.MaxLoads), origins.Max(static origin => origin.MaxLoads)) switch
    {
        var (least, most) when least == most => $"{most}",
        var (least, most) => $"{least} to {most}",
    };

    public static string Describe(SweepChange change) => change switch
    {
        SweepChange.Format => "the file can't be read by this version",
        SweepChange.Rules => "the rules changed",
        SweepChange.Code => "BowlBuster or EvilHop is another build",
        SweepChange.Disc => "the disc is another",
        SweepChange.Recordings => "its recordings changed",
        _ => throw new ArgumentOutOfRangeException(nameof(change)),
    };
}
