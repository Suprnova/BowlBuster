using BowlBuster.Tests.Recordings;
using System.Text.Json.Nodes;

namespace BowlBuster.Tests.Cli;

/// <summary>
/// A temporary folder of scripted recordings. It deletes only the folder it made.
/// </summary>
internal sealed class ScriptedLibraryFolder : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("bowlbuster-library-");

    public string Path => directory.FullName;

    public ScriptedLibraryFolder Add(string name, ScriptedGame game, bool complete = true, Func<JsonObject, JsonObject>? changeEvent = null)
    {
        ScriptedRecordingFolder.Write(directory.CreateSubdirectory(name), game, complete, changeEvent);
        return this;
    }

    public void Dispose() => directory.Delete(recursive: true);
}
