using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Loads;
using BowlBuster.Search;
using System.CommandLine;

namespace BowlBuster.Cli;

/// <summary>
/// What the commands that plan fillers share: the preferred levels, and printing a plan.
/// </summary>
internal static class PlanText
{
    /// <summary>
    /// The <c>--prefer</c> option.
    /// </summary>
    /// <param name="planning">The option it needs.</param>
    public static Option<string?> PreferOption(string planning) =>
        new("--prefer") { Description = $"With {planning}, the levels to use wherever they are as good as any other, best first: \"3K FB, NTWM FB, Dennis\"." };

    /// <summary>
    /// Reads the preferred levels.
    /// </summary>
    /// <returns>Their scenes, or <see langword="null"/> after saying on <paramref name="error"/> which can't be a filler.</returns>
    public static IReadOnlyList<string>? Preferred(string? levels, FillerSearch search, Vocabulary vocabulary, TextWriter error)
    {
        string[] names = levels?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
        string[] refused = [.. names.Where(name => !search.Candidates.Contains(vocabulary.SceneOf(name)))];
        if (refused is []) return [.. names.Select(vocabulary.SceneOf)];

        error.WriteLine($"Not recorded as a level that can be a filler: {string.Join(", ", refused)}.");
        return null;
    }

    /// <summary>
    /// Names a chain's levels as runners do.
    /// </summary>
    public static Chain Readable(Chain chain, Vocabulary vocabulary)
    {
        return new(
            chain.Burns,
            Named(chain.Origin),
            chain.Fillers.Select(filler => filler.Level is { } level ? new FillerStep(vocabulary.ResolveLevel(level), filler.Count) : filler),
            Named(chain.Target),
            chain.TargetPhases);

        LevelStep Named(LevelStep step) => new(vocabulary.ResolveLevel(step.Level), step.Costumes);
    }

    /// <summary>
    /// Prints a chain's plans, those that are the same on several phases as one.
    /// </summary>
    public static void Write(IReadOnlyList<FillerPlan> plans, Vocabulary vocabulary, TextWriter output)
    {
        foreach (IGrouping<(string Fillers, string Check), FillerPlan> same in plans.GroupBy(static plan => (string.Join(" > ", plan.Chain?.Fillers ?? []), Check(plan))))
        {
            FillerPlan plan = same.First();
            PhaseSet phases = new([.. same.Select(static phase => phase.TargetPhase)]);
            if (plan.Chain is not { } chain)
            {
                output.WriteLine($"  plan       none on the {phases} load: {same.Key.Check}");
                continue;
            }

            output.WriteLine($"  plan       {Readable(chain.IsFull ? chain : new Chain(null, chain.Origin, chain.Fillers, chain.Target, phases), vocabulary)}");
            output.WriteLine($"             {same.Key.Check}");
        }
    }

    private static string Check(FillerPlan plan)
    {
        if (plan.StoppedAt is { } position) return $"no level can fill position {position}";

        return string.Join(" · ",
        [
            .. plan.Fillers.All(static filler => filler.Rating is LandingRating.Clean) ? ["clean throughout"] : Array.Empty<string>(),
            .. At("unsafe", static filler => filler.Rating is LandingRating.Unsafe),
            .. At("unknown", static filler => filler.Rating is LandingRating.Unknown),
            .. At("shifts its save at a reset", static filler => filler.ShiftsSave),
            $"{plan.Switches} level switch(es)",
        ]);

        string[] At(string what, Func<PlannedFiller, bool> applies)
        {
            int[] positions = [.. plan.Fillers.Where(applies).Select(static filler => filler.Position)];
            return positions is [] ? [] : [$"{what} at {string.Join(", ", positions)}"];
        }
    }
}

/// <summary>
/// A plan as <c>--json</c> prints it. What each filler's landing does is <c>chain --json</c>'s, given the finished chain.
/// </summary>
internal sealed record PlanOutput(Phase TargetPhase, string? Chain, int Switches, int? StoppedAt, IReadOnlyList<PlannedFiller> Fillers)
{
    public static PlanOutput Of(FillerPlan plan, Vocabulary vocabulary) =>
        new(plan.TargetPhase, plan.Chain is { } chain ? PlanText.Readable(chain, vocabulary).ToString() : null, plan.Switches, plan.StoppedAt, plan.Fillers);
}
