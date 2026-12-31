using BowlBuster.Catalog;
using BowlBuster.Landings;
using BowlBuster.Platforms;

namespace BowlBuster.Classification;

/// <summary>
/// Prints landings classified by the rules, as text for a terminal.
/// </summary>
/// <remarks>
/// A landing prints as a line that counts its effects, crashes and unknowns, then the render path, then every field the
/// write touches in address order: where it is, its value before and after, and what that does. The objects a lookup
/// slot affects are indented under it.
/// </remarks>
/// <param name="profile">The platform the landings are on.</param>
/// <param name="vocabulary">The vocabulary of the catalog the landings were classified by, which gives each effect kind and unknown reason its meaning.</param>
/// <param name="detail">How much to print.</param>
public sealed class LandingView(PlatformProfile profile, Vocabulary vocabulary, Detail detail)
{
    private const int Indent = 11;
    private const int NestedIndent = Indent + 2;
    private const int ValuesColumn = 73;
    private const int StatusColumn = 85;
    private const int LabelWidth = 10;
    private const int TextWidth = 90;

    /// <summary>
    /// Writes one landing.
    /// </summary>
    /// <param name="classification">The landing's classification.</param>
    /// <param name="output">Receives the text. It holds no line that says which load the landing is in.</param>
    public void Write(LandingClassification classification, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentNullException.ThrowIfNull(output);

        ReportText text = new(profile, classification.Landing, detail);
        output.WriteLine(Summary(classification));
        output.WriteLine();
        WriteLines(output, "  render", Indent, [.. Body(classification.Render, text.Report(classification.Render), Indent), .. Details(classification.Render, text)]);

        foreach (FieldClassification field in classification.Fields)
        {
            output.WriteLine();
            WriteLines(output, $"  S+0x{FirstWritten(field.Field) - classification.Landing.Sphere.Address:X}", Indent, Lines(field, text));

            foreach ((int index, FieldClassification lost) in field.Affected.Index())
                WriteLines(output, "", NestedIndent, Affected(lost, isCutOff: index > 0, text));
        }
    }

    /// <summary>
    /// Counts what a landing does, in a line.
    /// </summary>
    /// <param name="classification">The landing's classification.</param>
    /// <returns>Its effects, crashes and unknowns, as <c>2 effects · 1 suspected crash</c>, or <c>no effects</c>.</returns>
    public static string Summary(LandingClassification classification)
    {
        ArgumentNullException.ThrowIfNull(classification);

        Ruling[] rulings = [classification.Render, .. classification.Fields, .. classification.Fields.SelectMany(static field => field.Affected)];
        string[] counts =
        [
            .. Count(rulings.Sum(static ruling => Kinds(ruling).Count()), "effect", "effects"),
            .. Count(rulings.Count(static ruling => ruling.Crash is not null), "crash", "crashes"),
            .. Count(rulings.Count(static ruling => ruling.Unknown is { Reason: RuleReader.SuspectedCrash }), "suspected crash", "suspected crashes"),
            .. Count(rulings.Count(static ruling => ruling.Unknown is { Reason: not RuleReader.SuspectedCrash }), "unknown", "unknowns"),
        ];
        return counts is [] ? "no effects" : string.Join(" · ", counts);

        static string[] Count(int count, string one, string several) => count is 0 ? [] : [$"{count} {(count is 1 ? one : several)}"];
    }

    /// <summary>
    /// Says where a field is: its object, and its name in it.
    /// </summary>
    /// <param name="field">The field.</param>
    /// <returns>The place, as <see cref="Write"/> prints it.</returns>
    public string Place(FieldClassification field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return Where(field, new PlaceText(profile));
    }

    private static void WriteLines(TextWriter output, string head, int indent, IEnumerable<string> lines)
    {
        foreach ((int index, string line) in lines.Index())
            output.WriteLine((index is 0 ? head.PadRight(Indent) : new string(' ', indent)) + line);
    }

    private static uint FirstWritten(LandingField field) => field.Address + field.Writes.Min(static write => write.FieldOffset);

    private static IEnumerable<Effect> Kinds(Ruling ruling) => ruling.Effects.Where(static effect => effect.Kind is not Effect.NoneKind);

    private IEnumerable<string> Lines(FieldClassification field, ReportText text)
    {
        string where = Where(field, text.Places);
        string report = text.Report(field);
        string values = $"{text.Values.Original(field)} → {text.Values.Value(field)}";
        bool isUnchanged = field.Verdict is EngineVerdict.Unchanged;
        bool isOneLine = isUnchanged || field.Verdict is EngineVerdict.Padding or EngineVerdict.Freed or EngineVerdict.AboveHeap
            or EngineVerdict.Volatile or EngineVerdict.UnknownRegion or EngineVerdict.EmptySlot;

        return
        [
            isUnchanged ? $"{where}   {report}" : isOneLine ? $"{where}: {report}" : AtColumn(where, ValuesColumn - Indent, values),
            .. Body(field, isOneLine ? null : report, Indent),
            .. detail is Detail.Full ? Memory(field, isOneLine && !isUnchanged ? values : null, text) : [],
            .. Details(field, text),
        ];
    }

    private IEnumerable<string> Affected(FieldClassification lost, bool isCutOff, ReportText text)
    {
        string where = lost.Target is LookupTarget ? "an object that isn't known" : Where(lost, text.Places);
        return [$"{where}{(isCutOff ? HomeSlot(lost) : null)}", .. Body(lost, text.Report(lost), NestedIndent), .. Details(lost, text)];
    }

    private static string? HomeSlot(FieldClassification lost)
    {
        if (FieldIdentity.Of(lost) is not { Region: not "lookup", Id: { } id } || lost.Field is not { Name: LookupEntryName zeroed, Region.Block: { } table }) return null;

        uint home = id % (table.Size / LookupTableNamer.SlotSize);
        return home == zeroed.Slot ? " · its home slot is this one" : $" · its home slot is {home}, before this one";
    }

    private static string Where(FieldClassification field, PlaceText places) => field.Target switch
    {
        LookupTarget { Entry: { IsPointer: var isPointer } entry } => $"{places.Of(entry)} · {(isPointer ? "pointer" : "id")}{Held(entry)}",
        RuleTarget { Owner.Region: "pointer-array" } or VerdictTarget => places.Of(field),
        UnknownRegionTarget => $"{places.Of(field)}, {Classifier.Offset(field.Field.Region.Offset)}",
        _ => $"{places.Of(field)} · {FieldIdentity.Of(field).Name}",
    };

    private static string? Held(LookupEntryName entry) => entry switch
    {
        { Asset.Name: { Length: > 0 } name } => $" ({name})",
        { Id: { } id } => $" (id 0x{id:X8})",
        _ => null,
    };

    /// <summary>The report and the tags, with the status at the end of the last of them.</summary>
    private static string[] Body(Ruling ruling, string? report, int indent)
    {
        string[] lines = [.. new[] { report, string.Join(" · ", Tags(ruling)) }.OfType<string>().Where(static line => line is not "")];
        if (ruling.Status is { } status && lines is [.., var last]) lines[^1] = AtColumn(last, StatusColumn - indent, $"[{RuleReader.Name(status)}]");
        return lines;
    }

    private static IEnumerable<string> Tags(Ruling ruling)
    {
        string? traced = ruling.Traced ? " (trace complete)" : null;

        foreach (Effect effect in Kinds(ruling)) yield return effect.At is { } at ? $"{effect.Kind} {Timing(at)}" : effect.Kind;
        if (ruling.Crash is { } crash) yield return $"crash {Timing(crash)}{traced}";
        if (ruling.Unknown is { Reason: RuleReader.SuspectedCrash } suspected) yield return $"suspected crash{(suspected.Suspect is { } window ? $" {Timing(window)}" : null)}{traced}";
        else if (ruling.Unknown is { } unknown) yield return $"unknown: {unknown.Reason}";
        foreach (Hypothesis hypothesis in ruling.Hypotheses) yield return $"tests {hypothesis.Id}";
    }

    private static string Timing(EffectTime at) => at switch
    {
        EffectTime.Now => "now",
        EffectTime.Event => "at its next event",
        EffectTime.Reset => "at the next reset",
        EffectTime.Exit => "when the scene is left",
        EffectTime.View => "once in view",
        _ => throw new ArgumentOutOfRangeException(nameof(at)),
    };

    private static string Timing(CrashWindow window) => window switch
    {
        { From: CrashStage.Event } => "at its next event",
        { From: CrashStage.View } => "once in view",
        { From: CrashStage.Exit } => "when the scene is left",
        { From: CrashStage.Play, By: CrashStage.Play } => "during play",
        { From: CrashStage.Play, By: CrashStage.Reset } => "during play or at the next reset",
        { From: CrashStage.Play, By: CrashStage.Leave } => "during play, at the latest when the scene resets or is left",
        { From: CrashStage.Reset, By: CrashStage.Reset } => "at the next reset",
        { From: CrashStage.Reset, By: CrashStage.Leave } => "at the next reset or when the scene is left, whichever comes first",
        _ => throw new ArgumentOutOfRangeException(nameof(window)),
    };

    private static IEnumerable<string> Memory(FieldClassification field, string? values, ReportText text)
    {
        string written = field.Written is CatalogNames.WrittenBoth ? "zero and 4.1f" : field.Written;
        return
        [
            .. Labelled("at", Address(field.Field, text.Places)),
            .. Labelled("written", $"{written}, over {(field.Write is CatalogNames.WriteWhole ? "the whole" : "part of the")} field"),
            .. Labelled("values", values),
            .. Labelled("original", text.PointerTarget(field) is { } target ? $"{Source(field.Original)}; {text.Values.Original(field)} {target}" : Source(field.Original)),
        ];
    }

    private static string Address(LandingField field, PlaceText places)
    {
        string?[] parts =
        [
            $"0x{field.Address:X8}",
            field.Name switch
            {
                LiveObjectName live => places.Of(live with { Asset = null }),
                LayerAssetName { Layer: var layer } => PlaceText.Layer(layer),
                _ => null,
            },
            field.Region switch
            {
                { Kind: RegionKind.Block, Block: { } block } => $"{Classifier.Offset(field.Region.Offset)} in {PlaceText.Allocated(block.Request.Caller)}",
                _ => null,
            },
        ];
        return string.Join(", ", parts.OfType<string>());
    }

    private static string Source(FieldBytes original) => original switch
    {
        { Source: ByteSource.Capture } => "from the capture",
        { Source: ByteSource.Disk } => "from the disc",
        { Source: ByteSource.Allocator } => "computed from the allocation",
        { Reason: Unavailable.VolatileOriginal } => "unknown: the game rebuilds it every frame",
        _ => "unknown: nothing holds it",
    };

    private IEnumerable<string> Details(Ruling ruling, ReportText text) => detail is not Detail.Full ? [] :
    [
        .. Labelled("rule", ruling.Rule is { } rule ? ruling.Outcome is { } outcome ? $"{rule.Id} › {outcome.Id}" : rule.Id : null),
        .. Labelled("why", text.Explanation(ruling)),
        .. Labelled("notes", ruling.Outcome?.Notes, ruling.Rule?.Notes),
        .. Labelled("evidence", [.. ruling.Outcome?.Evidence.Select(Cited) ?? []]),
        .. Labelled("kinds", [.. Kinds(ruling).Select(static effect => effect.Kind).Distinct().Select(kind => $"{kind}: {vocabulary.EffectKinds[kind]}")]),
        .. Labelled("unknown", ruling.Unknown is { Reason: var reason } ? $"{reason}: {vocabulary.UnknownReasons[reason]}" : null),
        .. Labelled("tests", [.. ruling.Hypotheses.Select(static hypothesis => $"{hypothesis.Id}: {hypothesis.Idea}")]),
    ];

    private static string Cited(Evidence evidence) => evidence switch
    {
        RunEvidence run => $"run {run.Run}",
        RecordingEvidence recording => $"recording {recording.Recording}",
        ExecutableEvidence executable => $"exe {executable.Platform} 0x{executable.Address:X}: {executable.Shows}",
        _ => throw new ArgumentOutOfRangeException(nameof(evidence)),
    };

    private static IEnumerable<string> Labelled(string label, params IEnumerable<string?> paragraphs) => paragraphs
        .OfType<string>()
        .SelectMany(static text => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .SelectMany(Wrapped)
        .Select((line, index) => (index is 0 ? label : "").PadRight(LabelWidth) + line);

    private static IEnumerable<string> Wrapped(string paragraph)
    {
        string line = "";
        foreach (string word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line is not "" && line.Length + 1 + word.Length > TextWidth)
            {
                yield return line;
                line = "";
            }

            line = line is "" ? word : $"{line} {word}";
        }

        if (line is not "") yield return line;
    }

    private static string AtColumn(string left, int column, string right) => $"{left.PadRight(column - 3)}   {right}";
}
