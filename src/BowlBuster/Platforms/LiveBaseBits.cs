namespace BowlBuster.Platforms;

/// <summary>
/// The bits of a live object's <c>baseFlags</c> the executable has been read for. They begin as the asset's own
/// flags, but the game gives some bits live meanings, so EvilHop's asset flags don't name them.
/// </summary>
[Flags]
public enum LiveBaseBits
{
    /// <summary>No bit is set.</summary>
    None = 0,

    /// <summary>The object handles events and fires its links.</summary>
    Enabled = 0x1,

    /// <summary>The object's state is saved with the scene.</summary>
    Persistent = 0x2,

    /// <summary>Set by the object's init; marks an object that gets the per-base work when the scene is left.</summary>
    Initialised = 0x4,

    /// <summary>Set by the UI show code, and tested before an entity is drawn or its model culled.</summary>
    Shown = 0x10,
}
