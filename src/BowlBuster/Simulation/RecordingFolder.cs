using BowlBuster.Catalog;
using BowlBuster.Loads;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Replay;
using System.Collections.Concurrent;

namespace BowlBuster.Simulation;

/// <summary>
/// Every recording under a folder that a chain can be simulated from, with their captures.
/// </summary>
/// <remarks>
/// A capture is read from disk once and kept, since a chain replays the same load many times.
/// </remarks>
public sealed class RecordingFolder : ICaptureSource
{
    private readonly Dictionary<string, FileCaptureSource> sources;
    private readonly ConcurrentDictionary<(string Recording, string Capture), ILoadCapture?> captures = [];

    private RecordingFolder(IReadOnlyList<Found> found)
    {
        Found[] usable = [.. found.Where(static recording => recording.Validated is not null).DistinctBy(static recording => recording.Validated!.Recording.Id)];

        sources = usable.ToDictionary(static recording => recording.Validated!.Recording.Id, static recording => new FileCaptureSource(recording.Path));
        Library = new RecordingLibrary(usable.Select(static recording => recording.Validated!));
        RecordingIds = [.. sources.Keys.Order(StringComparer.Ordinal)];
        LeftOut =
        [
            .. found.Except(usable).Select(static recording => recording.LeftOut
                ?? new LeftOutRecording(recording.Path, LeftOutReason.Duplicate, $"another folder holds {recording.Validated!.Recording.Id}")),
        ];
    }

    /// <summary>
    /// The recordings' loads.
    /// </summary>
    public RecordingLibrary Library { get; }

    /// <summary>
    /// The <see cref="Recording.Id"/> of every recording in <see cref="Library"/>, in order.
    /// </summary>
    public IReadOnlyList<string> RecordingIds { get; }

    /// <summary>
    /// The recordings under the folder that aren't in <see cref="Library"/>, in path order.
    /// </summary>
    public IReadOnlyList<LeftOutRecording> LeftOut { get; }

    /// <summary>
    /// Reads and replays every recording under a folder, at any depth.
    /// </summary>
    /// <param name="path">The folder, which may be a recording's own directory.</param>
    /// <param name="profile">The platform to replay on.</param>
    /// <param name="vocabulary">Names the costumes each load wore.</param>
    /// <returns>The recordings. One that can't be used is in <see cref="LeftOut"/>.</returns>
    /// <exception cref="DirectoryNotFoundException">There is no such folder.</exception>
    public static RecordingFolder Read(string path, PlatformProfile profile, Vocabulary vocabulary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(vocabulary);

        return new RecordingFolder(
        [
            .. Directory.EnumerateFiles(path, RecordingDirectory.EventsFile, SearchOption.AllDirectories)
                .Select(static events => Path.GetDirectoryName(events)!)
                .Order(StringComparer.Ordinal)
                .AsParallel()
                .AsOrdered()
                .Select(directory => ReadOne(directory, profile, vocabulary)),
        ]);
    }

    /// <inheritdoc/>
    public ILoadCapture? Find(string recordingId, string captureId) => sources.TryGetValue(recordingId, out FileCaptureSource? source)
        ? captures.GetOrAdd((recordingId, captureId), _ => source.Find(recordingId, captureId))
        : null;

    private static Found ReadOne(string path, PlatformProfile profile, Vocabulary vocabulary)
    {
        Recording recording;
        try
        {
            recording = RecordingDirectory.Read(path, vocabulary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            return LeaveOut(LeftOutReason.Unreadable, exception.Message);
        }

        RecordedLoad[] loads = [.. recording.Segments.SelectMany(static segment => segment.Loads)];
        string bootScene = loads.FirstOrDefault(static load => load.Load is null)?.Key.Scene ?? recording.Basis.BootScene;
        if (bootScene != CounterBasis.Retail.BootScene) return LeaveOut(LeftOutReason.OtherDisc, $"its disc boots into {bootScene}");
        if (loads.All(static load => load.Heap.Requests.Count is 0)) return LeaveOut(LeftOutReason.NoHeapLog, "it logged no heap requests");

        RecordingValidation validation = new ReplayValidator(profile, new FileCaptureSource(path)).Validate(recording);
        return validation.IsAccepted ? new Found(path, validation.Recording, null) : LeaveOut(LeftOutReason.Rejected, validation.Rejection.ToString());

        Found LeaveOut(LeftOutReason reason, string detail) => new(path, null, new LeftOutRecording(path, reason, detail));
    }

    private sealed record Found(string Path, ValidatedRecording? Validated, LeftOutRecording? LeftOut);
}

/// <summary>
/// A recording no chain can be simulated from.
/// </summary>
/// <param name="Path">The recording's directory.</param>
/// <param name="Reason">Why it can't be used.</param>
/// <param name="Detail">What was found.</param>
public sealed record LeftOutRecording(string Path, LeftOutReason Reason, string Detail);

/// <summary>
/// Why a recording can't be used to simulate a chain.
/// </summary>
public enum LeftOutReason
{
    /// <summary>It is incomplete, or a file of it can't be read.</summary>
    Unreadable,

    /// <summary>It logged no heap requests, so there is nothing to replay.</summary>
    NoHeapLog,

    /// <summary>It was recorded on a disc that doesn't boot as the retail one does.</summary>
    OtherDisc,

    /// <summary>Replay validation rejected it.</summary>
    Rejected,

    /// <summary>Another folder holds a usable recording with the same ID.</summary>
    Duplicate,
}
