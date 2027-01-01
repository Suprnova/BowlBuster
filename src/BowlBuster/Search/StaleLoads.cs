using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Simulation;

namespace BowlBuster.Search;

/// <summary>
/// Tells the loads that set the sphere from those that write through a stale one.
/// </summary>
internal static class StaleLoads
{
    extension(RecordingLibrary library)
    {
        /// <summary>
        /// Whether a load sets the sphere, so a chain can start from it.
        /// </summary>
        public bool SetsSphere(LoadKey key, PlatformProfile profile) =>
            library.Find(key).Any(source => source.Load.Heap.Requests.OfType<PoolAllocRequest>().Any(request => request.Caller == profile.Sites.Sphere));

        /// <summary>
        /// Whether a load keeps the sphere an earlier one set and reaches the write, so it has a landing.
        /// </summary>
        public bool HasLanding(LoadKey key, PlatformProfile profile) =>
            !library.SetsSphere(key, profile) && library.Find(key).Any(static source => source.Load.Heap.Cutoff is not null);
    }
}
