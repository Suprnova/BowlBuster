using BowlBuster.Platforms;

namespace BowlBuster.Classification.Conditions;

/// <summary>
/// <c>drive.update</c>: what a platform's drive update does on the frame after the landing: <c>idle</c> when it reads
/// neither the entity riding the platform nor the one that just left it, <c>reads</c> when it reads one, and <c>faults</c>
/// when a pointer it reads one through is null or overwritten.
/// </summary>
/// <remarks>
/// <para>
/// The update (<c>0x15BCE0</c>) returns when both pointers are null (<c>0x15BCF3</c>). It then counts down two timers and
/// works out each entity's share of the motion: the old one's falls to 0 (<c>0x15BD04</c>-<c>0x15BD7B</c>) and the new
/// one's rises to 1 (<c>0x15BD2E</c>-<c>0x15BD8E</c>).
/// </para>
/// <para>
/// It reads the old entity's model while its share isn't 0, unless the pointer is null (<c>0x15C0E2</c>-<c>0x15C0F3</c>), and
/// the new one's while its share isn't 0, with no null check (<c>0x15C279</c>-<c>0x15C28B</c>).
/// </para>
/// </remarks>
/// <param name="profile">The platform.</param>
internal sealed class DriveUpdate(PlatformProfile profile) : LiveObjectPredicate(profile, "drive.update")
{
    private const float Frame = 1f / 60;
    private const float ShortestFade = 1e-5f;

    /// <inheritdoc/>
    protected override ConditionValue ValueOf(LiveObject live)
    {
        uint current = live.After("drv.driver");
        uint old = live.After("drv.odriver");
        if (current is 0 && old is 0) return ConditionValue.Of("idle");

        bool readsOld = old is not 0 && OldShare(live) is not 0;
        bool readsCurrent = Share(live) is not 0;
        bool faults = (readsOld && live.Writes("drv.odriver")) || (readsCurrent && (current is 0 || live.Writes("drv.driver")));

        return ConditionValue.Of(faults ? "faults" : readsOld || readsCurrent ? "reads" : "idle");
    }

    private static float OldShare(LiveObject live)
    {
        float left = live.SingleAfter("drv.otmr") - Frame;
        float whole = live.SingleAfter("drv.otm");
        return left <= 0 || float.Abs(whole) <= ShortestFade ? 0 : left / whole;
    }

    private static float Share(LiveObject live)
    {
        float timer = live.SingleAfter("drv.tmr");
        if (timer <= 0) return live.SingleAfter("drv.s");

        float left = timer - Frame;
        return left <= 0 ? 1 : 1 - (left / live.SingleAfter("drv.tm"));
    }
}
