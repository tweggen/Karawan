using System;
using System.Linq;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.tale;
using engine.world;
using nogame.characters;
using nogame.characters.citizen;
using static engine.Logger;

namespace nogame.quests.Request;


/**
 * The stand-in for a TALE NPC the player gives a lift (KAR-526, lift passenger L-b;
 * docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md §2.2). While the real NPC is held
 * (TaleManager.HoldForPlayer), this entity - with the NPC's own model - follows the player.
 *
 * Built like the taxi's waiting guest, with two differences that matter: no Fragment, so it has
 * no Owner and neither a fragment purge nor the wiper removes it when the player drives away;
 * and no physics body at all, so nothing can run it over and it pushes nothing.
 */
public static class LiftPassenger
{
    public const string PhysicsName = "nogame.quests.request.passenger";


    /**
     * Create the stand-in for <paramref name="npc"/> at <paramref name="at"/>; <paramref name="onCreated"/>
     * gets the entity on the logical thread. Fire and forget: failures are logged, not thrown.
     */
    public static async void Spawn(NpcSchedule npc, Vector3 at, Action<Entity> onCreated)
    {
        try
        {
            var cmd = ModelOf(npc);
            /*
             * The behaviour drives the animation every frame (AnimationDriver) - the guard in
             * CharacterAnimationDriverTests follows it from here. The quest reaches it later
             * through the entity's Behavior component.
             */
            var creator = new EntityCreator()
            {
                CharacterModelDescription = cmd,
                PhysicsName = PhysicsName,
                Position = at,
                InitialAnimName = cmd.IdleAnimName,
                BehaviorFactory = _ => new FollowPlayerBehavior
                {
                    IdleAnimName = cmd.IdleAnimName,
                    WalkAnimName = cmd.WalkAnimName,
                    RunAnimName = cmd.RunAnimName
                }
            };

            await creator.CreateAsync();

            I.Get<Engine>().QueueEntitySetupAction(PhysicsName, e =>
            {
                creator.CreateLogical(e);
                onCreated?.Invoke(e);
            });
        }
        catch (Exception e)
        {
            Warning($"LiftPassenger: unable to create the stand-in for NPC {npc?.NpcId}: {e}");
        }
    }


    /** The NPC's own model (TaleSpawnOperator.ModelFor); a generic citizen when its cluster or role is unknown. */
    public static CharacterModelDescription ModelOf(NpcSchedule npc)
    {
        var cd = I.Get<ClusterList>().GetClusterList().FirstOrDefault(c => c.Index == npc.ClusterIndex);
        var roles = I.Get<RoleRegistry>();
        if (cd != null && roles.Has(npc.Role))
            return TaleSpawnOperator.ModelFor(cd, npc, roles.Get(npc.Role).Models);
        return CharacterModelDescriptionFactory.CreateCitizen(builtin.tools.RandomSource.Mixed("passenger-" + npc.NpcId));
    }
}
