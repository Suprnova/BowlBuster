using BowlBuster.Catalog;
using BowlBuster.Recordings;
using BowlBuster.Sweeps;
using System.CommandLine;
using System.Diagnostics;

namespace BowlBuster.Cli;

/// <summary>
/// <c>bowlbuster sweep</c>: simulates every recorded origin into every recorded target and stores what each landing does.
/// </summary>
/// <remarks>
/// It can be stopped at any point and run again: a target is stored when it is finished, and what is stored and still
/// holds isn't simulated again. Exits 64 when a level named isn't a recorded origin or target, 65 when the recordings
/// hold no origin or no target, and 66 when a folder can't be read.
/// </remarks>
internal static class SweepCommand
{
    private const int DefaultMaxLoads = 600;

    public static Command Build(TextWriter output, TextWriter error)
    {
        Option<int> maxLoads = new("--max-loads") { Description = "The most loads from an origin to a target.", DefaultValueFactory = static _ => DefaultMaxLoads };
        Option<string?> origins = new("--origins") { Description = "The levels to start from, in every recorded costume, separated by commas; else every one recorded." };
        Option<string?> targets = new("--targets") { Description = "The levels to land in, separated by commas; else every one recorded." };
        Option<int> threads = new("--threads") { Description = "How many threads to use; else half the processors.", DefaultValueFactory = static _ => Math.Max(1, Environment.ProcessorCount / 2) };
        SweepOptions inputs = new();
        AtLeastOne(maxLoads);
        AtLeastOne(threads);

        Command command = new("sweep", "Simulate every recorded origin into every recorded target, and store what each landing does.") { maxLoads, origins, targets, threads };
        inputs.AddTo(command);
        command.SetAction(parsed => inputs.WithSweep(parsed, error, (sweep, rules, describe) =>
        {
            if (sweep.Origins is [] || sweep.Targets is [])
            {
                error.WriteLine(sweep.Origins is [] ? "No recorded load sets the sphere, so no chain can start." : "No recorded load has a landing.");
                return CommandLineApp.Rejected;
            }

            if (Chosen(parsed.GetValue(origins), sweep.Origins, rules.Vocabulary, "an origin", error) is not { } from
                || Chosen(parsed.GetValue(targets), sweep.Targets, rules.Vocabulary, "a target", error) is not { } into)
                return CommandLineApp.Usage;

            describe(output);
            Run(sweep, from, into, parsed.GetValue(maxLoads), parsed.GetValue(threads), output);
            return CommandLineApp.Success;
        }));
        return command;
    }

    private static void AtLeastOne(Option<int> option) => option.Validators.Add(result =>
    {
        if (result.GetValueOrDefault<int>() < 1) result.AddError($"{option.Name} is at least 1.");
    });

    private static IReadOnlyList<LoadKey>? Chosen(string? levels, IReadOnlyList<LoadKey> recorded, Vocabulary vocabulary, string role, TextWriter error)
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

    private static void Run(Sweep sweep, IReadOnlyList<LoadKey> origins, IReadOnlyList<LoadKey> targets, int maxLoads, int threads, TextWriter output)
    {
        output.WriteLine($"sweeping    {origins.Count} origin(s) into {targets.Count} target(s), up to {maxLoads} load(s) apart, on every phase, with {threads} thread(s)");

        int width = CacheCommand.Width(targets);
        Stopwatch total = Stopwatch.StartNew();
        int swept = 0;
        foreach ((int index, LoadKey target) in targets.Index())
        {
            Stopwatch one = Stopwatch.StartNew();
            SweepProgress progress = sweep.Run(target, origins, maxLoads, threads);
            if (progress.Swept > 0) swept++;

            int left = targets.Count - index - 1;
            string estimate = swept > 0 && left > 0 ? $"; {left} target(s) left, about {Minutes(total.Elapsed / swept * left)}" : "";
            output.WriteLine($"{CacheCommand.Name(target).PadRight(width)} {(progress.Swept > 0 ? $"{progress.Swept} origin(s) in {one.Elapsed.TotalSeconds:F0} s, {progress.Kept} kept" : "already stored")}{estimate}");
        }

        output.WriteLine($"done        in {total.Elapsed.TotalMinutes:F1} min");
    }

    private static string Minutes(TimeSpan time) => time.TotalMinutes < 1 ? "a minute" : $"{time.TotalMinutes:F0} min";
}
