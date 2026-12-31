using BowlBuster.Catalog;
using BowlBuster.Landings;

namespace BowlBuster.Classification;

/// <summary>
/// What a field the write touches is to the classifier: a field a <see cref="Rule"/> is chosen for, or one the engine
/// classifies on its own.
/// </summary>
public abstract record FieldTarget;

/// <summary>
/// The object or record a field belongs to, as a rule is chosen by it.
/// </summary>
/// <param name="Region">The region, as a rule file names it.</param>
/// <param name="Chain">
/// The object's type chain, most general first, ending with its most specific type: a subtype when the object's
/// discriminators were read (<c>Base</c>, <c>Entity</c>, <c>PLAT</c>, <c>PLAT/Mechanism</c>).
/// </param>
/// <param name="ObjectName">The asset name of the object, or for a pointer array of the object that owns it; <see langword="null"/> when it has none or none is known.</param>
/// <param name="Element">Which object, record or entry of its block it is, or <see langword="null"/> when the block holds one.</param>
/// <param name="Id">The object's asset ID, or <see langword="null"/> when it has none or none is known.</param>
public sealed record FieldOwner(string Region, IReadOnlyList<string> Chain, string? ObjectName, int? Element, uint? Id)
{
    /// <summary>
    /// The most specific type of <see cref="Chain"/>.
    /// </summary>
    public string Type => Chain[^1];
}

/// <summary>
/// A field a rule can claim.
/// </summary>
/// <param name="Owner">The object it belongs to.</param>
/// <param name="Field">The field as a rule names it: a layout's field, or an EvilHop path with each index written <c>[]</c>.</param>
public sealed record RuleTarget(FieldOwner Owner, string Field) : FieldTarget;

/// <summary>
/// Bytes of a named object its layout doesn't name, which the engine gives <c>unnamed-field</c>.
/// </summary>
/// <param name="Owner">The object the bytes belong to.</param>
/// <param name="Offset">The offset of the first byte in the object.</param>
public sealed record UnnamedFieldTarget(FieldOwner Owner, uint Offset) : FieldTarget;

/// <summary>
/// A field a subtype's rule or hypothesis claims, on an object whose discriminator has no original bytes, which the
/// engine gives <c>no-original-bytes</c> rather than fall back to the rules of the object's type.
/// </summary>
/// <param name="Owner">The object, its chain ending at the type whose discriminator couldn't be read.</param>
/// <param name="Field">The field.</param>
/// <param name="Discriminator">The discriminator that couldn't be read.</param>
public sealed record UnreadDiscriminatorTarget(FieldOwner Owner, string Field, string Discriminator) : FieldTarget;

/// <summary>
/// A block no namer names, or a block's header, which the engine gives <c>unknown-region</c>.
/// </summary>
/// <param name="Caller">The return address of the block's allocation, which keys the unknown.</param>
public sealed record UnknownRegionTarget(uint Caller) : FieldTarget;

/// <summary>
/// An entry of the lookup table, which is classified by the objects whose lookups the write changes.
/// </summary>
/// <param name="Entry">The entry.</param>
public sealed record LookupTarget(LookupEntryName Entry) : FieldTarget;

/// <summary>
/// Memory the engine classifies without a rule.
/// </summary>
/// <param name="Verdict">What the memory is.</param>
public sealed record VerdictTarget(EngineVerdict Verdict) : FieldTarget;

/// <summary>
/// What the engine says of a field without a rule. A <see cref="VerdictTarget"/> is one of <see cref="Padding"/>,
/// <see cref="Freed"/>, <see cref="AboveHeap"/> and <see cref="Volatile"/>; the rest come from classifying.
/// </summary>
public enum EngineVerdict
{
    /// <summary>The field's value equals its original: the landing changes nothing.</summary>
    Unchanged,

    /// <summary>A layer's padding or slack, or alignment padding between blocks: nothing reads it.</summary>
    Padding,

    /// <summary>Memory the load popped and nothing reused.</summary>
    Freed,

    /// <summary>Memory above every allocation of the load.</summary>
    AboveHeap,

    /// <summary>A block the game rebuilds every frame, so its original bytes can't be known.</summary>
    Volatile,

    /// <summary>A block no namer names, or a block's header.</summary>
    UnknownRegion,

    /// <summary>A named object, at bytes its layout doesn't name.</summary>
    UnnamedField,

    /// <summary>A field a subtype claims, on an object whose discriminator has no original bytes.</summary>
    UnreadDiscriminator,

    /// <summary>No rule claims the field, or none matched and the last one inherited.</summary>
    NoRule,

    /// <summary>A lookup slot: what the write does is what it does to the objects whose lookups it changes.</summary>
    Lookup,

    /// <summary>A lookup slot that was empty, so probing just continues past it.</summary>
    EmptySlot,
}

/// <summary>
/// Extends <see cref="EngineVerdict"/>.
/// </summary>
public static class EngineVerdicts
{
    /// <summary>
    /// The verdict as a result names it in place of an outcome.
    /// </summary>
    /// <param name="verdict">The verdict.</param>
    /// <returns>Its name.</returns>
    public static string OutcomeName(this EngineVerdict verdict) => verdict switch
    {
        EngineVerdict.Unchanged => "unchanged",
        EngineVerdict.Padding => "padding",
        EngineVerdict.Freed => "freed",
        EngineVerdict.AboveHeap => "above-heap",
        EngineVerdict.Volatile => "volatile",
        EngineVerdict.UnknownRegion => "unknown-region",
        EngineVerdict.UnnamedField => "unnamed-field",
        EngineVerdict.UnreadDiscriminator => "unread-discriminator",
        EngineVerdict.NoRule => "no-rule",
        EngineVerdict.Lookup => "lookup",
        EngineVerdict.EmptySlot => "empty-slot",
        _ => throw new ArgumentOutOfRangeException(nameof(verdict)),
    };
}
