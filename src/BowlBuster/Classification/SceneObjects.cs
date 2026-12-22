using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace BowlBuster.Classification;

/// <summary>
/// How a load's scene uses its objects: which it updates every frame, which its ring controller lists, what sends events
/// to each by ID, and what each does in the pause menu.
/// </summary>
/// <remarks>
/// Everything is read from the load's capture, at the addresses its recorded run had, as it was before the landing. A set
/// is <see langword="null"/> when the capture doesn't hold all it is built from.
/// </remarks>
internal sealed class SceneObjects
{
    private const uint IdOffset = 0x4;
    private const uint TypeOffset = 0x8;
    private const uint LinkCountOffset = 0x9;
    private const uint FlagsOffset = 0xA;
    private const uint LinksOffset = 0xC;
    private const uint AssetFlagsOffset = 0x6;

    private const uint LinkSize = 0x20;
    private const uint LinkTargetOffset = 0x4;
    private const uint LinkParameterOffset = 0x18;
    private const uint LinkCheckOffset = 0x1C;

    private const uint GroupCountOffset = 0x8;

    private const byte CounterType = 0x16;
    private const byte ConditionalType = 0x1F;
    private const byte ScriptType = 0x2A;
    private const uint ScriptCountOffset = 0xC;
    private const uint ScriptEventsOffset = 0x14;
    private const uint ScriptEventSize = 0x20;
    private const uint ScriptTargetOffset = 0x4;
    private const uint ScriptParameterOffset = 0x1C;

    private const byte RingControllerType = 0x71;
    private const uint RingCountOffset = 0x1C;
    private const uint RingsOffset = 0x38;

    private static readonly ConditionalWeakTable<ILoadCapture, SceneObjects> Read = [];

    private readonly PlatformProfile profile;
    private readonly ILoadCapture capture;
    private readonly uint scene;
    private readonly AllocRequest? simpUpdates;
    private readonly Lazy<IReadOnlySet<uint>?> updated;
    private readonly Lazy<IReadOnlySet<uint>?> rings;
    private readonly Lazy<IReadOnlyDictionary<uint, EventSource>?> events;
    private readonly Lazy<IReadOnlyDictionary<uint, MenuRole>?> roles;
    private readonly Lazy<IReadOnlyList<(uint Id, uint Address)>?> objects;

    private SceneObjects(PlatformProfile profile, ILoadCapture capture, uint scene, AllocRequest? simpUpdates)
    {
        this.profile = profile;
        this.capture = capture;
        this.scene = scene;
        this.simpUpdates = simpUpdates;
        updated = new(() => Complete(ReadUpdated));
        rings = new(() => Complete(ReadRings));
        events = new(() => Complete(ReadEvents));
        roles = new(() => Complete(ReadRoles));
        objects = new(() => Complete(IReadOnlyList<(uint, uint)> () => [.. Objects().Select(live => (Word(live + IdOffset), live))]));
    }

    /// <summary>
    /// What sends an object events by its ID, the surest to come first.
    /// </summary>
    public enum EventSource
    {
        /// <summary>A link that every reset fires when it announces the scene's start.</summary>
        SceneBegin,

        /// <summary>A link that every reset fires when play resumes.</summary>
        GameStatePlay,

        /// <summary>A link that fires on a button.</summary>
        Pad,

        /// <summary>Any other link, or a script.</summary>
        Other,

        /// <summary>None, but a link or a script looks the object up to send along with another object's event.</summary>
        Parameter,
    }

    /// <summary>
    /// The recorded addresses of the objects whose update function the game calls every frame: the scene's update array and
    /// the SIMP update list.
    /// </summary>
    public IReadOnlySet<uint>? Updated => updated.Value;

    /// <summary>
    /// The IDs the scene's ring controllers list.
    /// </summary>
    public IReadOnlySet<uint>? Rings => rings.Value;

    /// <summary>
    /// The surest source of events of every object that has one, by ID.
    /// </summary>
    public IReadOnlyDictionary<uint, EventSource>? Events => events.Value;

    /// <summary>
    /// The role of every object that has one in the pause menu, by ID.
    /// </summary>
    public IReadOnlyDictionary<uint, MenuRole>? Roles => roles.Value;

    /// <summary>
    /// Finds an object by ID.
    /// </summary>
    /// <returns>The object's recorded address, or <see langword="null"/> when the scene has none or its capture can't say.</returns>
    public uint? AddressOf(uint id) => objects.Value?.Where(live => live.Id == id).Select(static live => (uint?)live.Address).FirstOrDefault();

    /// <summary>
    /// Reads a word of an object.
    /// </summary>
    /// <returns>The word, or <see langword="null"/> when the scene has no such object or its capture doesn't hold it.</returns>
    public uint? WordOf(uint id, uint offset)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        return AddressOf(id) is { } live && capture.TryRead(live + offset, bytes) ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : null;
    }

    /// <summary>
    /// The types of the objects the scene saves after an object: the persistent ones after it in the base array whose types
    /// save anything, or may.
    /// </summary>
    /// <returns>The types, or <see langword="null"/> when the scene has no such object or its capture can't say.</returns>
    public IReadOnlySet<byte>? SavedAfter(uint id) => AddressOf(id) is null ? null : Complete(() => objects.Value!
        .SkipWhile(live => live.Id != id)
        .Skip(1)
        .Where(live => ((LiveBaseBits)Byte(live.Address + FlagsOffset)).HasFlag(LiveBaseBits.Persistent))
        .Select(live => Byte(live.Address + TypeOffset))
        .Where(type => profile.Live.Find(type)?.SavedBits is not 0)
        .ToHashSet());

    /// <summary>
    /// Reads a load's scene.
    /// </summary>
    /// <returns>The scene, or <see langword="null"/> when the load has no capture or allocated no scene.</returns>
    public static SceneObjects? Of(LandingMemory memory, int position, PlatformProfile profile) =>
        memory.CaptureOf(position) is { } capture && memory.RequestAt(profile.Scene.SceneSite, position) is { } scene
            ? Read.GetValue(capture, found => new SceneObjects(profile, found, scene.Address, memory.RequestAt(SimpUpdatesSite(profile), position)))
            : null;

    private static uint SimpUpdatesSite(PlatformProfile profile) => profile.Scene.PointerArrays.Single(static array => array.Name is SceneStructures.SimpUpdates).Caller;

    private static T? Complete<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    private HashSet<uint> ReadUpdated() =>
        [.. Words(Word(SceneField("updates")), Word(SceneField("updateCount"))), .. simpUpdates is { } list ? Words(list.Address, list.Size / sizeof(uint)) : []];

    private HashSet<uint> ReadRings() => [.. Objects()
        .Where(live => Byte(live + TypeOffset) is RingControllerType)
        .Select(AssetOf)
        .SelectMany(asset => Words(asset + RingsOffset, Word(asset + RingCountOffset)))];

    private Dictionary<uint, EventSource> ReadEvents() => Objects()
        .SelectMany(live => Byte(live + TypeOffset) is ScriptType ? Links(live).Concat(ScriptEvents(live)) : Links(live))
        .GroupBy(static sent => sent.Target, static sent => sent.Source)
        .ToDictionary(static target => target.Key, static target => target.Min());

    private IReadOnlyDictionary<uint, MenuRole> ReadRoles()
    {
        uint[] objects = [.. Objects()];
        Dictionary<uint, uint> ids = objects.Distinct().ToDictionary(static live => live, live => Word(live + IdOffset));

        return new MenuRoles(
            objects.DistinctBy(live => ids[live]).ToDictionary(live => ids[live], KindOf),
            objects.SelectMany(live => LinksOf(live).Select(link => new SceneLink(ids[live], Word(link) & 0xFFFF, Word(link) >> 16, Word(link + LinkTargetOffset)))),
            objects.Where(live => KindOf(live) is MenuRoles.Kind.Group && AssetOf(live) is not 0)
                .DistinctBy(live => ids[live])
                .ToDictionary(live => ids[live], IReadOnlyList<uint> (live) => [.. ItemsOf(live).Select(item => ids.GetValueOrDefault(item))]))
            .Read();
    }

    private MenuRoles.Kind KindOf(uint live) => Byte(live + TypeOffset) switch
    {
        CounterType => MenuRoles.Kind.Counter,
        ConditionalType => MenuRoles.Kind.Conditional,
        var type when type == profile.Scene.GroupType => MenuRoles.Kind.Group,
        var type when profile.Live.Find(type)?.Family == LiveFamily.UI => MenuRoles.Kind.Element,
        _ => MenuRoles.Kind.Other,
    };

    private IEnumerable<uint> ItemsOf(uint group) => Words(Word(group + profile.Scene.GroupItemsOffset), Word(AssetOf(group) + GroupCountOffset) & 0xFFFF);

    private IEnumerable<uint> LinksOf(uint live) => Word(live + LinksOffset) is not 0 and var links
        ? Enumerable.Range(0, Byte(live + LinkCountOffset)).Select(index => links + ((uint)index * LinkSize))
        : [];

    private IEnumerable<(uint Target, EventSource Source)> Links(uint live)
    {
        foreach (uint link in LinksOf(live))
        {
            bool firesAtReset = Word(link + LinkCheckOffset) is 0 && Byte(live + TypeOffset) != profile.Scene.GroupType && IsEnabledAtReset(live);
            yield return (Word(link + LinkTargetOffset), (Word(link) & 0xFFFF) switch
            {
                >= 63 and <= 76 => EventSource.Pad,
                87 when firesAtReset => EventSource.SceneBegin,
                132 when firesAtReset => EventSource.GameStatePlay,
                _ => EventSource.Other,
            });
            yield return (Word(link + LinkParameterOffset), EventSource.Parameter);
        }
    }

    private IEnumerable<(uint Target, EventSource Source)> ScriptEvents(uint live)
    {
        uint asset = AssetOf(live);
        return Enumerable
            .Range(0, (int)Word(asset + ScriptCountOffset))
            .Select(index => asset + ScriptEventsOffset + ((uint)index * ScriptEventSize))
            .SelectMany(sent => new[] { (Word(sent + ScriptTargetOffset), EventSource.Other), (Word(sent + ScriptParameterOffset), EventSource.Parameter) });
    }

    /// <summary>
    /// A reset puts back the asset's flags, then a persistent object's saved ones, which the save took from the live object.
    /// </summary>
    private bool IsEnabledAtReset(uint live)
    {
        LiveBaseBits flags = (LiveBaseBits)Byte(live + FlagsOffset);
        if (!flags.HasFlag(LiveBaseBits.Persistent) && AssetOf(live) is not 0 and var asset) flags = (LiveBaseBits)Byte(asset + AssetFlagsOffset);

        return flags.HasFlag(LiveBaseBits.Enabled);
    }

    private uint AssetOf(uint live) =>
        profile.Live.Find(Byte(live + TypeOffset))?.Fields.FirstOrDefault(static field => field.Name is "asset") is { } asset ? Word(live + asset.Offset) : 0;

    private IEnumerable<uint> Objects() => Words(Word(SceneField("bases")), Word(SceneField("baseCount"))).Where(static live => live is not 0);

    private uint SceneField(string name) => scene + profile.Scene.Scene.Fields.Single(field => field.Name == name).Offset;

    private IEnumerable<uint> Words(uint address, uint count) => Enumerable.Range(0, (int)count).Select(index => Word(address + ((uint)index * sizeof(uint))));

    private uint Word(uint address)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        return capture.TryRead(address, bytes) ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : throw new EndOfStreamException($"The capture doesn't hold 0x{address:X8}.");
    }

    private byte Byte(uint address) => (byte)(Word(address & ~3u) >> (int)(8 * (address & 3)));
}
