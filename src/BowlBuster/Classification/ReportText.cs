using BowlBuster.Catalog;
using BowlBuster.Classification.Conditions;
using BowlBuster.Landings;
using BowlBuster.Platforms;
using System.Buffers.Binary;

namespace BowlBuster.Classification;

/// <summary>
/// Puts the rulings of one landing into words: an outcome's own text with its placeholders filled, or the engine's text
/// for a verdict or a rule that stopped.
/// </summary>
internal sealed class ReportText(PlatformProfile profile, Landing landing, Detail detail)
{
    private readonly StaleInstance stale = new(landing, profile);

    public PlaceText Places { get; } = new(profile);

    public ValueText Values { get; } = new(profile, landing.Memory, detail);

    /// <summary>
    /// What the ruling says, on one line. It starts with a capital unless it starts with a name, or continues the line
    /// that says where the field is, as the text of memory without an object does.
    /// </summary>
    public string Report(Ruling ruling) => ruling switch
    {
        { Outcome.Report: { } template } => Fill(Capitalised(template.Trim()), ruling),
        { Rule: not null } => Stopped(ruling),
        { Verdict: EngineVerdict.NoRule, Unknown.Key: FieldKey { Field: "" } } => "No rule covers the render path yet",
        { Verdict: EngineVerdict.NoRule, Unknown.Key: FieldKey key } => $"No rule covers {key.Type}.{key.Field} yet",
        FieldClassification field => Verdict(field),
        _ => throw new ArgumentOutOfRangeException(nameof(ruling)),
    };

    /// <summary>
    /// The outcome's explanation, or <see langword="null"/> when it has none.
    /// </summary>
    public string? Explanation(Ruling ruling) => ruling.Outcome?.Explanation is { } template ? Fill(Capitalised(template.Trim()), ruling) : null;

    /// <summary>
    /// What a pointer field's original value points at, or <see langword="null"/> for a field that isn't one pointer or
    /// whose original is null or unknown.
    /// </summary>
    public string? PointerTarget(FieldClassification field)
    {
        if (field.Field is not { Kind: ValueKind.Address, Size: sizeof(uint), Region.Block: not null } || field.Original.Bytes is not { } bytes) return null;

        uint pointer = BinaryPrimitives.ReadUInt32LittleEndian([.. bytes]);
        if (pointer is 0) return null;
        if (profile.Image.IsCode(pointer)) return "points into the executable's code";
        if (profile.Image.IsData(pointer)) return "points into the executable's data";

        return landing.Memory.Follow(field.Field.Address, pointer) is { } address && landing.Memory.Name(address) is { } name
            ? $"points at {Places.Of(name)}"
            : "points outside this load's live blocks";
    }

    private static string Capitalised(string template) => char.ToUpperInvariant(template[0]) + template[1..];

    private string Fill(string template, Ruling ruling) =>
        RuleReader.Placeholder().Replace(template, match => Placeholder(match.Groups[1].Value, ruling) ?? ValueText.Unknown);

    private string? Placeholder(string name, Ruling ruling) => (name, ruling) switch
    {
        ("object", FieldClassification field) => Subject(field),
        ("field", FieldClassification field) => FieldIdentity.Of(field).Name,
        ("value", FieldClassification field) => Values.Value(field),
        ("original", FieldClassification field) => Values.Original(field),
        ("block", FieldClassification field) => Places.Of(field),
        ("block", RenderClassification) => landing.Memory.Name(stale.AddressOf("flags")) is { } held ? Places.Of(held) : null,
        ("target", RenderClassification) => RenderTarget(),
        _ => ruling.Conditions.FirstOrDefault(condition => condition.Key == name).Value.Value,
    };

    private string? RenderTarget()
    {
        if (stale.ReadPointer("data", out uint data) is not null) return null;

        uint target = unchecked(data + BucketAdd.WorldSphere);
        return landing.Memory.Name(target) is { } name ? Places.Of(name)
            : profile.Image.IsData(target) ? "the executable's data"
            : "memory outside this load's live blocks";
    }

    private string Subject(FieldClassification field) =>
        FieldIdentity.Of(field) is { Region: "live" or "asset" } identity ? PlaceText.Object(identity) : Places.Of(field);

    private string Stopped(Ruling ruling)
    {
        (string condition, ConditionValue value) = ruling.Conditions.First(static condition => condition.Value.Reason is not null);
        string why = value.Reason switch
        {
            Unavailable.NoPredicate => $"isn't implemented for {profile.Platform} yet",
            Unavailable.NoOriginalBytes => "needs original bytes nothing holds",
            _ => "needs bytes the game rebuilds every frame",
        };
        return $"Whether this changes anything depends on {condition}, which {why}";
    }

    private string Verdict(FieldClassification field) => field.Verdict switch
    {
        EngineVerdict.Unchanged => $"already held {Values.Original(field)}: no effect",
        EngineVerdict.Padding => "nothing reads it",
        EngineVerdict.Freed => "nothing has reused it",
        EngineVerdict.AboveHeap => "memory no live object uses",
        EngineVerdict.Volatile => "rebuilt every frame, so what it held can't be known",
        EngineVerdict.UnknownRegion => "what this memory is isn't known",
        EngineVerdict.EmptySlot => "the slot was empty, so lookups continue past it as before",
        EngineVerdict.UnnamedField => $"What this part of {Subject(field)} holds isn't known",
        EngineVerdict.UnreadDiscriminator when field.Target is UnreadDiscriminatorTarget unread =>
            $"Which kind of {unread.Owner.Type} {Subject(field)} is isn't known: its {unread.Discriminator} has no original bytes",
        EngineVerdict.Lookup => Lookup(field),
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    private string Lookup(FieldClassification slot) => slot switch
    {
        { Unknown: not null } => "Which object this slot held isn't known",
        { Affected: [] } => "The same landing overwrites the slot's ID, so no lookup reaches this pointer",
        { Affected.Count: > 1 } => $"The zero ends the probe here: {slot.Affected.Count} objects can no longer be found",
        { Affected: [{ Target: RuleTarget { Field: CatalogNames.LookupInvalid } or UnreadDiscriminatorTarget { Field: CatalogNames.LookupInvalid } } lost] } =>
            $"Looking up {Subject(lost)} gives an invalid pointer",
        { Affected: [{ Target: LookupTarget }] } => "Looking up the object this slot held no longer works, and which object that is isn't known",
        { Affected: [var lost] } => $"{Subject(lost)} can no longer be found",
    };
}
