using System.ComponentModel;

namespace BowlBuster.Catalog;

/// <summary>
/// The shape of <c>vocabulary.yaml</c> as YAML deserializes it, before it is validated.
/// </summary>
internal sealed class VocabularyDocument
{
    [Description("Each costume's name, keyed by its four-character player archive.")]
    public Dictionary<string, CostumeEntry>? Costumes { get; set; }

    [Description("Each level's name, keyed by its scene tag.")]
    public Dictionary<string, LevelEntry>? Levels { get; set; }

    [Description("Each world's name and task slots, keyed by its number.")]
    public Dictionary<int, WorldEntry>? Worlds { get; set; }

    [Description("Each effect kind's name and its meaning in plain English.")]
    public Dictionary<string, string?>? EffectKinds { get; set; }

    [Description("Each unknown reason's name and its meaning in plain English.")]
    public Dictionary<string, string?>? UnknownReasons { get; set; }

    public sealed class CostumeEntry
    {
        [Description("The character who wears it.")]
        public string? Character { get; set; }

        [Description("The scene tag of its archive.")]
        public string? Archive { get; set; }

        [Description("Other names it is accepted by.")]
        public List<string>? Aliases { get; set; }
    }

    public sealed class LevelEntry
    {
        [Description("The level's name.")]
        public string? Name { get; set; }

        [Description("Other names it is accepted by.")]
        public List<string>? Aliases { get; set; }
    }

    public sealed class WorldEntry
    {
        [Description("The world's name.")]
        public string? Name { get; set; }

        [Description("The game's own name for it, when it differs.")]
        public string? Game { get; set; }

        [Description("Each task slot's name, keyed by its number.")]
        public Dictionary<int, TaskEntry>? Tasks { get; set; }
    }

    public sealed class TaskEntry
    {
        [Description("The task's name.")]
        public string? Name { get; set; }

        [Description("The game's own name for it, when it differs.")]
        public string? Game { get; set; }
    }
}
