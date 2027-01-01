using BowlBuster.Catalog;
using BowlBuster.Chains;
using BowlBuster.Classification;
using BowlBuster.Discs;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Search;
using BowlBuster.Simulation;
using System.CommandLine;
using System.Text.Json;

namespace BowlBuster.Cli;

/// <summary>
/// <c>bowlbuster fillers</c>: rates which levels can fill a chain's unnamed positions.
/// </summary>
/// <remarks>
/// Exits 64 when the chain can't be simulated or has no unnamed filler, 65 when a load has no recording, the heap runs
/// out or the origin sets no sphere, and 66 when the recordings or the disc can't be read.
/// </remarks>
internal static class FillersCommand
{
    public static Command Build(TextWriter output, TextWriter error)
    {
        Argument<string> chain = new("chain") { Description = "The chain, in quotes, with \"non-SB xN\" for the loads to fill: \"TR03 (Mermaid Man) > non-SB x11 > GG02\". Levels already named stay." };
        Option<DirectoryInfo?> recordings = RecordingInputs.RecordingsOption();
        Option<DirectoryInfo?> disc = RecordingInputs.DiscOption("to name assets from");
        Option<DirectoryInfo> catalog = CatalogCommand.CatalogOption();
        Option<bool> plan = new("--plan") { Description = "Also choose a level for each position, switching as rarely as possible, and check the finished chain." };
        Option<bool> json = new("--json") { Description = "Print the result as JSON, with what every level's landing does." };

        Command command = new("fillers", "Rate which levels can fill a chain's unnamed positions.") { chain, plan, recordings, disc, catalog, json };
        command.SetAction(parsed => CatalogCommand.WithCatalog(parsed.GetRequiredValue(catalog), error, rules => Run(
            parsed.GetRequiredValue(chain),
            parsed.GetValue(plan),
            parsed.GetValue(recordings),
            RecordingInputs.Disc(parsed.GetValue(disc)),
            rules,
            parsed.GetValue(json),
            output,
            error)));
        return command;
    }

    private static int Run(string text, bool plan, DirectoryInfo? named, DirectoryInfo? disc, RuleCatalog rules, bool json, TextWriter output, TextWriter error)
    {
        PlatformProfile profile = PlatformProfile.XboxNtscU;
        if (ChainCommand.Parse(text, rules.Vocabulary, error) is not { } chain) return CommandLineApp.Usage;
        if (chain.Fillers.All(static filler => filler.Level is not null))
        {
            error.WriteLine("The chain has no position to fill: write \"non-SB xN\" for the loads to choose levels for.");
            return CommandLineApp.Usage;
        }

        return RecordingInputs.WithFolder(named, disc, rules.Vocabulary, error, (folder, recordings) =>
        {
            DiscLayers? layers = disc is null ? null : new(disc.FullName, profile);
            ChainSimulator Simulator() => new(profile, folder.Library, folder, layers);

            IReadOnlyList<PhaseResult> unfilled = Simulator().Simulate(chain, rules.Vocabulary.SceneOf);
            if (ChainCommand.Report(unfilled, error) is not CommandLineApp.Success and var failure) return failure;
            if (unfilled[0].Result.Loads[0].Status is not LoadStatus.SetsSphere)
            {
                error.WriteLine($"{chain.Origin} doesn't set the sphere, so no chain can start there.");
                return CommandLineApp.Rejected;
            }

            FillerSearch search = new(profile, folder.Library, Simulator, new Classifier(rules, profile));
            IReadOnlyList<FillerPhase> phases = search.Rate(chain, rules.Vocabulary.SceneOf);
            IReadOnlyList<FillerPlan?> plans = plan
                ? [.. search.Plan(chain, rules.Vocabulary.SceneOf, phases).Select(made => made with { Chain = Readable(made.Chain, rules.Vocabulary) })]
                : [.. phases.Select(static _ => (FillerPlan?)null)];

            if (json)
            {
                output.WriteLine(JsonSerializer.Serialize(FillersOutput.Of(chain, phases, plans, folder, rules), LandingResult.JsonOptions));
                return CommandLineApp.Success;
            }

            output.WriteLine(chain);
            RunInputs.Write(rules, folder, recordings, disc, output);
            output.WriteLine($"rated       {string.Join(", ", search.Candidates.Select(rules.Vocabulary.ResolveLevel))}");
            foreach ((FillerPhase phase, FillerPlan? made) in phases.Zip(plans)) Write(phase, made, rules.Vocabulary, output);
            return CommandLineApp.Success;
        });
    }

    private static void Write(FillerPhase phase, FillerPlan? plan, Vocabulary vocabulary, TextWriter output)
    {
        output.WriteLine();
        output.WriteLine($"Target on the {PhaseSet.Ordinal(phase.TargetPhase)} load");
        if (plan is not null) Write(plan, output);
        foreach (FillerPosition position in phase.Positions)
        {
            output.WriteLine($"  position {position.Position}");
            output.WriteLine($"    clean    {Levels(position, LandingRating.Clean)}");
            output.WriteLine($"    unknown  {Levels(position, LandingRating.Unknown)}");
        }

        IGrouping<string, RatedFiller>[] unsafeLevels = [.. phase.Positions.SelectMany(static position => position.Levels).Where(static level => level.Rating is LandingRating.Unsafe).GroupBy(static level => level.Scene)];
        if (unsafeLevels is []) return;

        output.WriteLine("  unsafe");
        foreach (IGrouping<string, RatedFiller> level in unsafeLevels)
        {
            output.WriteLine($"    {vocabulary.ResolveLevel(level.Key)}");
            foreach (IGrouping<string, int> reason in level.SelectMany(static filler => filler.Reasons.Select(reason => (Why: Describe(reason), filler.Position))).Distinct().GroupBy(static reason => reason.Why, static reason => reason.Position))
                output.WriteLine($"      {reason.Key}: {string.Join(", ", reason)}");
        }

        string Levels(FillerPosition position, LandingRating rating) =>
            string.Join(", ", position.Levels.Where(level => level.Rating == rating).Select(level => $"{vocabulary.ResolveLevel(level.Scene)}{(level.ShiftsSave ? " (shifts its save at a reset)" : "")}")) is { Length: > 0 } levels ? levels : "none";
    }

    private static void Write(FillerPlan plan, TextWriter output)
    {
        if (plan.Chain is null)
        {
            output.WriteLine($"  plan       none: no level can fill position {plan.StoppedAt}");
            return;
        }

        string[] notes =
        [
            .. At("unsafe", static filler => filler.Rating is LandingRating.Unsafe),
            .. At("unknown", static filler => filler.Rating is LandingRating.Unknown),
            .. At("shifts its save at a reset", static filler => filler.ShiftsSave),
        ];
        output.WriteLine($"  plan       {plan.Chain}");
        output.WriteLine($"             {(plan.Fillers.All(static filler => filler.Rating is LandingRating.Clean) ? "clean throughout · " : "")}{string.Concat(notes.Select(static note => $"{note} · "))}{plan.Switches} level switch(es)");

        string[] At(string what, Func<RatedFiller, bool> applies) =>
            [.. plan.Fillers.Where(applies).Select(static filler => filler.Position).ToArray() is { Length: > 0 } positions ? [$"{what} at {string.Join(", ", positions)}"] : Array.Empty<string>()];
    }

    private static Chain? Readable(Chain? chain, Vocabulary vocabulary) => chain is null ? null : new(
        chain.Burns,
        chain.Origin,
        chain.Fillers.Select(filler => new FillerStep(vocabulary.ResolveLevel(filler.Level!), filler.Count)),
        chain.Target,
        chain.TargetPhases);

    private static string Describe(Ruling reason) => $"{reason.Rule?.Id}, {reason.Outcome?.Id}";
}
