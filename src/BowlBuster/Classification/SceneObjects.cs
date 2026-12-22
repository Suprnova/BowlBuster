using BowlBuster.Landings;
using BowlBuster.Platforms;
using BowlBuster.Recordings;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace BowlBuster.Classification;

/// <summary>
/// How a load's scene uses its objects: which it updates every frame, which its ring controller lists, and what sends
/// events to each by ID.
/// </summary>
/// <remarks>
/// Everything is read from the load's capture, at the addresses its recorded run had, as it was before the landing. A set
/// is <see langword="null"/> when the capture doesn't hold all it is built from.
/// </remarks>
internal sealed class SceneObjects
{
    private const uint TypeOffset = 0x8;
    private const uint LinkCountOffset = 0x9;
    private const uint FlagsOffset = 0xA;
    private const uint LinksOffset = 0xC;
    private const uint AssetFlagsOffset = 0x6;

    private const uint LinkSize = 0x20;
    private const uint LinkTargetOffset = 0x4;
    private const uint LinkParameterOffset = 0x18;
    private const uint LinkCheckOffset = 0x1C;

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

    private SceneObjects(PlatformProfile profile, ILoadCapture capture, uint scene, AllocRequest? simpUpdates)
    {
        this.profile = profile;
        this.capture = capture;
        this.scene = scene;
        this.simpUpdates = simpUpdates;
        updated = new(() => Complete(ReadUpdated));
        rings = new(() => Complete(ReadRings));
        events = new(() => Complete(ReadEvents));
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

    private IEnumerable<(uint Target, EventSource Source)> Links(uint live)
    {
        uint links = Word(live + LinksOffset);
        if (links is 0) yield break;

        bool getsResetEvents = Byte(live + TypeOffset) != profile.Scene.GroupType && IsEnabledAtReset(live);

        for (uint link = links; link < links + (Byte(live + LinkCountOffset) * LinkSize); link += LinkSize)
        {
            bool firesAtReset = getsResetEvents && Word(link + LinkCheckOffset) is 0;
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
