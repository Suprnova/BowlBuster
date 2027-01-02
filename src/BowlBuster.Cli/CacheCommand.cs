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
