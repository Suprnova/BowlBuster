using BowlBuster.Classification;
using BowlBuster.Simulation;

namespace BowlBuster.Search;

/// <summary>
/// Chooses the levels of a <see cref="FillerPlan"/>, position by position.
/// </summary>
/// <remarks>
/// A level above whose heap the write falls is rated here by whether any earlier load covered the stale sphere, not by its
/// own table rating, which assumes the same level came before.
/// </remarks>
internal sealed class FillerPlanner
{
    private readonly IReadOnlyList<string?> named;
    private readonly string target;
    private readonly IReadOnlyList<SimulatedLoad> unfilled;
    private readonly IReadOnlyList<string> preferred;
    private readonly Dictionary<int, IReadOnlyList<RatedFiller>> candidates;

    private FillerPlanner(IReadOnlyList<string?> named, string target, IReadOnlyList<SimulatedLoad> unfilled, IReadOnlyList<FillerPosition> positions, IReadOnlyList<string> preferred)
    {
        this.named = named;
        this.target = target;
        this.unfilled = unfilled;
        this.preferred = preferred;
        candidates = positions.ToDictionary(static position => position.Position, static position => position.Levels);
    }

    /// <summary>
    /// Chooses a level for each unnamed position.
    /// </summary>
    /// <param name="named">The scene of each filler, from position 1, or <see langword="null"/> for one to choose.</param>
    /// <param name="target">The target's scene.</param>
    /// <param name="unfilled">The chain simulated with its unnamed fillers, for what the named ones leave behind. It can be empty when none is named.</param>
    /// <param name="positions">The candidates at each unnamed position.</param>
    /// <param name="preferred">The scenes to use wherever they are as good as any other, best first.</param>
    /// <returns>The choice.</returns>
    public static FillerChoice Choose(
        IReadOnlyList<string?> named, string target, IReadOnlyList<SimulatedLoad> unfilled, IReadOnlyList<FillerPosition> positions, IReadOnlyList<string> preferred) =>
        new FillerPlanner(named, target, unfilled, positions, preferred).Choose();

    private FillerChoice Choose()
    {
        List<string> scenes = [];
        HashSet<string> shifted = [];
        bool isCovered = false;

        for (int position = 1; position <= named.Count; position++)
        {
            if (named[position - 1] is { } scene)
            {
                scenes.Add(scene);
                isCovered = AfterNamed(position, isCovered);
                continue;
            }

            RatedFiller? pick = candidates[position]
                .Where(level => !shifted.Contains(level.Scene) && !(level.ShiftsSave && IsNamedAfter(position, level.Scene)))
                .Where(level => RatingOf(level, isCovered) is not LandingRating.Unsafe)
                .OrderBy(level => RatingOf(level, isCovered))
                .ThenBy(level => PreferenceOf(level.Scene))
                .ThenBy(level => level.Scene != scenes.LastOrDefault())
                .ThenByDescending(level => RunOf(level, isCovered))
                .ThenBy(static level => level.ShiftsSave)
                .ThenBy(static level => level.Scene, StringComparer.Ordinal)
                .FirstOrDefault();
            if (pick is null) return new FillerChoice(scenes, position);

            scenes.Add(pick.Scene);
            isCovered |= pick.CoversStaleSphere;
            if (pick.ShiftsSave) shifted.Add(pick.Scene);
        }

        return new FillerChoice(scenes, null);
    }

    private static LandingRating RatingOf(RatedFiller level, bool isCovered) => level switch
    {
        { IsAboveHeap: false } => level.Rating,
        _ when isCovered => LandingRating.Unknown,
        _ => LandingRating.Clean,
    };

    private int PreferenceOf(string scene) => preferred.Index().Where(level => level.Item == scene).Select(static level => level.Index).DefaultIfEmpty(preferred.Count).First();

    private bool IsNamedAfter(int position, string scene) => scene == target || named.Skip(position).Contains(scene);

    private bool AfterNamed(int position, bool isCovered) =>
        unfilled[position] is { Status: not LoadStatus.SetsSphere } load && (isCovered || load.CoversStaleSphere);

    /// <summary>
    /// How many unnamed positions in a row a level can fill without getting worse, ending at one that shifts its saved state.
    /// </summary>
    private int RunOf(RatedFiller first, bool isCovered)
    {
        LandingRating rating = RatingOf(first, isCovered);
        int length = 0;

        for (int position = first.Position; position <= named.Count; position++)
        {
            if (named[position - 1] is not null)
            {
                isCovered = AfterNamed(position, isCovered);
                continue;
            }

            if (candidates[position].FirstOrDefault(level => level.Scene == first.Scene) is not { } level || RatingOf(level, isCovered) > rating) break;

            length++;
            if (level.ShiftsSave) break;
            isCovered |= level.CoversStaleSphere;
        }

        return length;
    }
}

/// <summary>
/// What a <see cref="FillerPlanner"/> chose.
/// </summary>
/// <param name="Scenes">The scene of each filler, from position 1, up to where it stopped.</param>
/// <param name="StoppedAt">The first position no level can fill, or <see langword="null"/>.</param>
internal sealed record FillerChoice(IReadOnlyList<string> Scenes, int? StoppedAt);
