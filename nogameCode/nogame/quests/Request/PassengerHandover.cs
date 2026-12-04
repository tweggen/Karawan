using System;
using System.Collections.Concurrent;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.tale;
using static engine.Logger;

namespace nogame.quests.Request;


/**
 * The end of a lift (KAR-527; docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md §2.3, "the
 * handover"): the real NPC takes over from the stand-in without a gap and without a double.
 *
 * At the destination the stand-in first walks to the location's entry (at most MaxWalkSeconds),
 * then the held NPC is released there, and the stand-in stays until the real entity exists (at
 * most MaxWaitSeconds). On a failed or abandoned lift there is no walk: the NPC is released where
 * the stand-in stands. Runs on its own frame hook, because the quest has ended by then.
 */
public static class PassengerHandover
{
    public const float MaxWalkSeconds = 6f;
    public const float MaxWaitSeconds = 2f;

    /* The NPCs whose handover is under way: still held, legitimately, with no quest. */
    private static readonly ConcurrentDictionary<int, byte> _inProgress = new();

    public static bool IsInProgress(int npcId) => _inProgress.ContainsKey(npcId);


    /**
     * Hand <paramref name="npcId"/> back to TALE. <paramref name="locationId"/> &lt; 0 releases
     * it without a location at <paramref name="place"/>. Logical thread.
     */
    public static void Start(Entity passenger, int npcId, int locationId, Vector3 place, bool walkThere)
    {
        var eng = I.Get<Engine>();
        var tm = I.Get<TaleManager>();
        var behavior = _behaviorOf(passenger);
        if (!passenger.IsAlive || behavior == null)
        {
            tm.ReleaseFromPlayer(npcId, locationId, place, nogame.modules.tale.TaleNarrationBindings.GameNow());
            if (passenger.IsAlive) _remove(passenger);
            return;
        }

        _inProgress[npcId] = 0;
        if (walkThere) behavior.WalkTo = place;

        float walked = 0f, waited = 0f;
        bool released = false;
        EventHandler<float> onFrame = null;
        onFrame = (_, dt) =>
        {
            try
            {
                if (!released)
                {
                    walked += dt;
                    if (walkThere && !behavior.HasArrived && walked < MaxWalkSeconds && passenger.IsAlive) return;
                    tm.ReleaseFromPlayer(npcId, locationId, walkThere ? place : behavior.Position,
                        nogame.modules.tale.TaleNarrationBindings.GameNow());
                    released = true;
                    return;
                }

                waited += dt;
                if (!tm.IsMaterialized(npcId) && waited < MaxWaitSeconds && passenger.IsAlive) return;
            }
            catch (Exception e)
            {
                Warning($"PassengerHandover: NPC {npcId}: {e.Message}");
                if (!released) tm.ReleaseFromPlayer(npcId, locationId, place, nogame.modules.tale.TaleNarrationBindings.GameNow());
            }

            eng.OnLogicalFrame -= onFrame;
            _inProgress.TryRemove(npcId, out byte _);
            if (passenger.IsAlive) _remove(passenger);
            RequestQuestEvents.Push(RequestQuestEvents.Passenger, "handedOver");
        };
        eng.OnLogicalFrame += onFrame;
    }


    /** A short line from the passenger, under the quest's own completion toast. Logical thread. */
    public static void Say(string line)
    {
        var eToast = I.Get<Engine>().CreateEntity("nogame.quests.request.passenger.line");
        eToast.Set(new engine.draw.components.OSDText(
            new Vector2(393f - 200f, 175f), new Vector2(400f, 30f),
            line, 20, 0xffeeeeeeu, 0x88000000u, engine.draw.HAlign.Center));
        eToast.Set(new engine.behave.components.Behavior(
            new builtin.tools.AutoRemoveBehavior { Lifetime = 3.0f }) { MaxDistance = short.MaxValue });
    }


    private static FollowPlayerBehavior? _behaviorOf(in Entity passenger)
        => passenger.IsAlive && passenger.Has<engine.behave.components.Behavior>()
            ? passenger.Get<engine.behave.components.Behavior>().Provider as FollowPlayerBehavior
            : null;


    private static void _remove(Entity passenger) => I.Get<engine.joyce.HierarchyApi>().Delete(ref passenger);
}
