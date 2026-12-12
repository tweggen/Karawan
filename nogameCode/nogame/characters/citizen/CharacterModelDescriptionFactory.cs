using System;
using System.Collections.Generic;
using System.Numerics;
using builtin.tools;
using engine.geom;
using engine.physics;

namespace nogame.characters.citizen;

using engine.joyce;

public static class CharacterModelDescriptionFactory
{
    public static nogame.characters.CharacterModelDescription CreateCitizen(RandomSource rnd, IList<string> models = null)
    {
        // The role's pool, or the default one - one pick, shared with the NPC's name (TALE S5-d, NpcLooks).
        string strModel = engine.tale.NpcLooks.ModelFile(rnd, models);
        bool isMale = engine.tale.NpcLooks.IsMale(strModel);
        float propMaxDistance = (float)engine.Props.Get("nogame.characters.citizen.maxDistance", 100f);

        return new()
        {
            WalkAnimName = isMale?"Walk_Male":"Walk_InPlace_Female",
            RunAnimName = "Run_InPlace",
            IdleAnimName = "Idle_Generic",
            DeathAnimName = "Death_FallForwards",
            PunchRightAnim = "Punch_RightHand",   // S4b (KAR-545): in every NPC pack
            AnimationPackName = "locomotion",
            ModelBaseBone = "Root_M",
            ModelUrl = strModel,
            Scale = "1",
            PhysicsDistance = 10f,
            InstantiateModelParams = new()
            {
                GeomFlags = 0
                            | InstantiateModelParams.BUILD_PHYSICS
                            /*
                             * We better have the cititen non-tangible to not stop the
                             * car or anybody running through them. They may, however, react.
                             */
                            // | InstantiateModelParams.PHYSICS_TANGIBLE
                            | InstantiateModelParams.PHYSICS_DETECTABLE
                            | InstantiateModelParams.PHYSICS_CALLBACKS
                ,
                MaxVisibilityDistance = propMaxDistance,
                MaxBehaviorDistance = propMaxDistance,
                MaxAudioDistance = propMaxDistance,
                MaxPhysicsDistance = 4f,

                PhysicsAABB = new AABB(new Vector3(-0.30f, 0f, -0.15f), new Vector3(0.3f, 1.85f, 0.15f)),
                SolidLayerMask = CollisionProperties.Layers.Npc,
                SensitiveLayerMask = CollisionProperties.Layers.NpcCharacterSensitive
            }
        };
    }

}
