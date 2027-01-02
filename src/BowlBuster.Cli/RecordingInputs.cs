using BowlBuster.Catalog;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using BowlBuster.Replay;
using BowlBuster.Simulation;
using System.CommandLine;

namespace BowlBuster.Cli;

/// <summary>
/// What the commands that read recordings share: the extracted disc, a folder of recordings, and reading and validating one.
/// </summary>
internal static class RecordingInputs
{
    /// <summary>The environment variable naming the extracted disc when <c>--disc</c> doesn't.</summary>
    public const string DiscVariable = "BOWL_DISC";

    /// <summary>The environment variable naming the folder of recordings when <c>--recordings</c> doesn't.</summary>
    public const string RecordingsVariable = "BOWL_RECORDINGS";

    /// <summary>
    /// The <c>--disc</c> option.
    /// </summary>
    /// <param name="purpose">What the command reads the disc for, completing "The extracted disc, ...".</param>
    public static Option<DirectoryInfo?> DiscOption(string purpose) =>
        new("--disc") { Description = $"The extracted disc, {purpose}; else {DiscVariable}." };

    /// <summary>
    /// The <c>--recordings</c> option.
    /// </summary>
    public static Option<DirectoryInfo?> RecordingsOption() =>
        new("--recordings") { Description = $"The folder of recordings to simulate from; else {RecordingsVariable}." };

    /// <summary>
    /// Reads every recording under a folder and uses them.
    /// </summary>
    /// <param name="named">The folder <c>--recordings</c> named, else the one <see cref="RecordingsVariable"/> names.</param>
    /// <param name="disc">The disc the command will read, checked to be a directory.</param>
    /// <param name="vocabulary">The names to read the recordings with.</param>
    /// <param name="error">Where problems go.</param>
    /// <param name="use">Uses the recordings and their folder, and gives the exit code.</param>
    /// <returns>The exit code.</returns>
    public static int WithFolder(DirectoryInfo? named, DirectoryInfo? disc, Vocabulary vocabulary, TextWriter error, Func<RecordingFolder, DirectoryInfo, int> use)
    {
        if (Recordings(named) is not { } recordings)
        {
            error.WriteLine($"Name the folder of recordings with --recordings or {RecordingsVariable}.");
            return CommandLineApp.Usage;
        }

        if (new[] { recordings, disc }.FirstOrDefault(static directory => directory is { Exists: false }) is { } missing)
        {
            error.WriteLine($"{missing.FullName} isn't a directory.");
            return CommandLineApp.Unreadable;
        }

        return use(RecordingFolder.Read(recordings.FullName, PlatformProfile.XboxNtscU, vocabulary), recordings);
    }

    /// <summary>
    /// The disc <c>--disc</c> named, else the one <see cref="DiscVariable"/> names, else none.
    /// </summary>
    public static DirectoryInfo? Disc(DirectoryInfo? named) =>
        named ?? Named(DiscVariable);

    /// <summary>
    /// The folder of recordings <c>--recordings</c> named, else the one <see cref="RecordingsVariable"/> names, else none.
    /// </summary>
    public static DirectoryInfo? Recordings(DirectoryInfo? named) =>
        named ?? Named(RecordingsVariable);

    /// <summary>
    /// A directory that comes with the program, or <see langword="null"/> when it has none.
    /// </summary>
    /// <param name="name">The directory's name.</param>
    /// <param name="program">The program's own directory, unless it is the one running.</param>
    public static DirectoryInfo? Beside(string name, string? program = null) =>
        new DirectoryInfo(Path.Combine(program ?? AppContext.BaseDirectory, name)) is { Exists: true } found ? found : null;

    /// <summary>
    /// The directory an environment variable names, or <see langword="null"/> when it isn't set.
    /// </summary>
    public static DirectoryInfo? Named(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } path ? new DirectoryInfo(path) : null;

    /// <summary>
    /// Reads a recording and replays it.
    /// </summary>
    /// <param name="directory">The recording's directory.</param>
    /// <param name="disc">The disc the command will read, checked to be a directory.</param>
    /// <param name="vocabulary">Loads the names to read the recording with.</param>
    /// <param name="error">Where problems go.</param>
    /// <returns>The replayed recording, or <see langword="null"/> after saying why on <paramref name="error"/> when it or the disc can't be read.</returns>
    public static ReplayedRecording? Read(DirectoryInfo directory, DirectoryInfo? disc, Func<Vocabulary> vocabulary, TextWriter error)
    {
        if (disc is { Exists: false })
        {
            error.WriteLine($"Cannot read the disc: {disc.FullName} isn't a directory.");
            return null;
        }

        Recording recording;
        try
        {
            recording = RecordingDirectory.Read(directory.FullName, vocabulary());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or CatalogException)
        {
            error.WriteLine($"Cannot read the recording: {exception.Message}");
            return null;
        }

        FileCaptureSource captures = new(directory.FullName);
        return new ReplayedRecording(recording, captures, new ReplayValidator(PlatformProfile.XboxNtscU, captures).Validate(recording));
    }
}

/// <summary>
/// A recording read and replayed.
/// </summary>
/// <param name="Recording">The recording.</param>
/// <param name="Captures">Its captures.</param>
/// <param name="Result">What replay validation said.</param>
internal sealed record ReplayedRecording(Recording Recording, FileCaptureSource Captures, RecordingValidation Result)
{
    /// <summary>The exit code for the replay's result.</summary>
    public int ExitCode => Result.IsAccepted ? CommandLineApp.Success : CommandLineApp.Rejected;
}
