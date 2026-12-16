using DefaultEcs;
using engine;
using engine.behave;
using engine.joyce.components;
using engine.physics;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * KAR-587: what a knocked-down NPC does - falls where it stands with the recover animation (the
 * character's DeathAnimName, as RecoverBehavior plays it after a crash), lies still, and after
 * FightPhases.DownSeconds tells its part to get up. The next part's behaviour animates it on.
 *
 * It does not move: its body is kinematic since the engage part, so nothing pushes it. Collisions go
 * to CitizenCollisionRouter like every NPC behaviour's: a vehicle still knocks it over (crash), and
 * the player's hand on it is ignored mid-fight (TaleEntityStrategy._onHitEvent).
 */
public class KnockedDownBehavior : ABehavior
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    private readonly KnockedDownStrategyPart _part;
    private readonly int _npcId;
    private readonly CharacterModelDescription _cmd;
    private bool _fallen;
    private float _lying;


    public KnockedDownBehavior(KnockedDownStrategyPart part, int npcId, CharacterModelDescription cmd)
    {
        _part = part;
        _npcId = npcId;
        _cmd = cmd;
    }


    public override void OnCollision(ContactEvent cev)
    {
        base.OnCollision(cev);
        CitizenCollisionRouter.Dispatch(cev.ContactInfo.PropertiesA, cev.ContactInfo.PropertiesB,
            cev.ContactInfo.ContactNormal);
    }


    public override void Behave(in Entity entity, float dt)
    {
        if (!entity.IsAlive) return;

        /*
         * Consumed only once the animation took - as RecoverBehavior: an animation state that is not
         * ready yet would cost the fall outright.
         */
        if (!_fallen && entity.Has<GPUAnimationState>() && entity.Has<FromModel>())
        {
            var model = entity.Get<FromModel>().Model;
            _fallen = true == entity.Get<GPUAnimationState>().AnimationState?.SetAnimation(
                model, _cmd.DeathAnimName, 0, true);
            if (_fallen) Trace(_dc, $"NPC {_npcId} goes down.");
        }

        _lying += dt;
        if (_lying >= FightPhases.DownSeconds)
        {
            Trace(_dc, $"NPC {_npcId} gets up after {_lying:F1} s.");
            _part.GetUp();
        }
    }
}
