using System;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.behave;
using engine.physics;
using engine.tale;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * TALE S4b (KAR-541; plan §2.2): what a confronting NPC does each frame - notice the player, close
 * in on the walking floor, stand at striking distance (the strike itself comes with B-b), and
 * break off when the fight is over.
 *
 * It moves its transform directly, like the lift passenger; its body is kinematic and follows.
 * The approach is a straight line with a line-of-sight check: a player who gets round a corner
 * gets away. Collisions are forwarded to CitizenCollisionRouter like every NPC behaviour's, so
 * the player's punch still reaches the strategy.
 */
public class ConfrontBehavior : ABehavior
{
    private static readonly string[] _noticeLines = { "You again.", "Big mistake.", "Remember me?", "That's him." };

    private readonly ConfrontStrategyPart _part;
    private readonly int _npcId;
    private readonly CharacterModelDescription _cmd;

    private bool _placed;
    private Vector3 _position;
    private Quaternion _orientation = Quaternion.Identity;
    private float _elapsed;
    private float _sinceLos;
    private float _blockedFor;
    private bool _noticed;
    private AnimationDriver _driver;
    private string _clip;

    /* B-b (KAR-545): the strike. */
    private float _sinceStrike;      // since the last strike started (the 30 s timeout counts from it)
    private float _strikeT = -1f;    // time into the current strike, < 0 when not striking
    private bool _strikeChecked;
    private float _nextStrikeIn;


    public ConfrontBehavior(ConfrontStrategyPart part, int npcId, CharacterModelDescription cmd)
    {
        _part = part;
        _npcId = npcId;
        _cmd = cmd;
    }


    public override void OnAttach(in Engine engine0, in Entity entity0)
    {
        base.OnAttach(engine0, entity0);
        if (entity0.Has<engine.physics.components.Body>())
        {
            ref var cBody = ref entity0.Get<engine.physics.components.Body>();
            cBody.PhysicsObject?.MakeKinematic(ref cBody.Reference);
        }
    }


    public override void OnCollision(ContactEvent cev)
    {
        base.OnCollision(cev);
        CitizenCollisionRouter.Dispatch(cev.ContactInfo.PropertiesA, cev.ContactInfo.PropertiesB,
            cev.ContactInfo.ContactNormal);
    }


    public override void Behave(in Entity entity, float dt)
    {
        if (!entity.IsAlive || _part.EndReason != null) return;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;

        if (!_placed)
        {
            if (!entity.Has<engine.joyce.components.Transform3ToWorld>()) return;
            _position = entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
            _placed = true;
        }

        Vector3 player = gameState.PlayerPosition;
        var toPlayer = (player - _position) with { Y = 0f };
        float distance = toPlayer.Length();
        _elapsed += dt;
        _sinceStrike += dt;

        if (nogame.modules.fight.KnockoutModule.IsKnockedOut) { _part.BreakOff(ConfrontEvents.ReasonKnockout); return; }
        if (gameState.PlayerEntity == 0) { _part.BreakOff(ConfrontEvents.ReasonShip); return; }
        if (distance > ConfrontationRules.BreakOffDistance) { _part.BreakOff(ConfrontEvents.ReasonDistance); return; }
        // Thirty seconds without a strike (B-b: counted from the last one - ten strikes take ~22 s).
        if (_sinceStrike > ConfrontationRules.TimeoutSeconds) { _part.BreakOff(ConfrontEvents.ReasonTimeout); return; }
        if (ConfrontationRules.TooAfraid(I.Get<TaleManager>().GetSchedule(_npcId)))
        {
            _part.BreakOff(ConfrontEvents.ReasonFled);
            return;
        }

        if (_strikeT >= 0f)
        {
            _strike(entity, gameState, player, dt);
            return;
        }
        if (distance > 1e-3f) _face(toPlayer);
        _nextStrikeIn -= dt;

        string clip = _cmd.IdleAnimName;
        if (_elapsed < ConfrontationRules.NoticeSeconds)
        {
            if (!_noticed)
            {
                _noticed = true;
                nogame.quests.Request.PassengerHandover.Say(_noticeLines[(uint)_npcId % _noticeLines.Length]);
            }
        }
        else if (distance > ConfrontationRules.StrikeRange)
        {
            if (!_lineOfSight(player, dt))
            {
                if (_blockedFor >= 1f) { _part.BreakOff(ConfrontEvents.ReasonBlocked); return; }
            }
            float step = MathF.Min(ConfrontationRules.ApproachSpeed * dt, distance - ConfrontationRules.StrikeRange);
            var next = _position + Vector3.Normalize(toPlayer) * step;
            next.Y = _floorAt(next, entity);
            _position = next;
            clip = _cmd.RunAnimName;
        }
        else if (_nextStrikeIn <= 0f && _cmd.PunchRightAnim != null)
        {
            _startStrike(entity);
            return;
        }

        I.Get<engine.joyce.TransformApi>().SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
        _animate(entity, clip);
    }


    /*
     * The strike (plan §2.3): the punch clip, once, from the frame the player's punch starts at;
     * a logical hit test at the contact moment; then back to idle (a one-shot holds its last
     * frame by itself). No NPC hand: the hit is a test of distance and angle.
     */
    private void _startStrike(in Entity entity)
    {
        _strikeT = 0f;
        _strikeChecked = false;
        _sinceStrike = 0f;
        _nextStrikeIn = ConfrontationRules.StrikeInterval;
        ConfrontEvents.Push(ConfrontEvents.Strike, _npcId.ToString());
        if (entity.Has<engine.joyce.components.GPUAnimationState>() && entity.Has<engine.joyce.components.FromModel>())
        {
            var model = entity.Get<engine.joyce.components.FromModel>().Model;
            entity.Get<engine.joyce.components.GPUAnimationState>().AnimationState?.SetAnimation(
                model, _cmd.PunchRightAnim, ConfrontationRules.StrikeStartFrame, isOneShot: true);
        }
        _clip = _cmd.PunchRightAnim;
    }


    private void _strike(in Entity entity, nogame.GameState gameState, in Vector3 player, float dt)
    {
        _strikeT += dt;
        if (!_strikeChecked && _strikeT >= ConfrontationRules.StrikeContactSeconds)
        {
            _strikeChecked = true;
            var forward = Vector3.Transform(-Vector3.UnitZ, _orientation);
            if (gameState.PlayerEntity == 1 && ConfrontationRules.StrikeLands(_position, forward, player))
            {
                gameState.Health = Math.Max(0, gameState.Health - ConfrontationRules.StrikeDamage);
                ConfrontEvents.Push(ConfrontEvents.PlayerHit, ConfrontationRules.StrikeDamage.ToString());
                nogame.modules.fight.KnockoutModule.Flash($"-{ConfrontationRules.StrikeDamage}");
            }
        }
        I.Get<engine.joyce.TransformApi>().SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
        if (_strikeT >= ConfrontationRules.StrikeSeconds)
        {
            _strikeT = -1f;
            _clip = null;          // back to idle on the next frame
            _driver.Reset();
        }
    }


    private void _face(in Vector3 flat)
    {
        _orientation = Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(flat), Vector3.UnitY));
    }


    /** The walking floor, as the walker finds it: a built surface below, else the terrain. */
    private static float _floorAt(in Vector3 at, in Entity self)
    {
        float terrain = I.Get<engine.world.MetaGen>().Loader.GetWalkingHeightAt(at);
        float? surface = HoverSurfaceProbe.SurfaceBelow(I.Get<engine.physics.API>(), at, self);
        return HoverSurfaceProbe.WalkingFloorHeight(terrain, surface);
    }


    /*
     * A ray at eye height toward the player, four times a second; anything static in between
     * (a building, the terrain) blocks it. Blocked for a second, the NPC gives up.
     */
    private bool _lineOfSight(in Vector3 player, float dt)
    {
        _sinceLos += dt;
        if (_sinceLos < 0.25f) return _blockedFor <= 0f;
        _sinceLos = 0f;

        var eye = _position + new Vector3(0f, 1.5f, 0f);
        var target = player + new Vector3(0f, 1.5f, 0f);
        bool blocked = false;
        I.Get<engine.physics.API>().RayCastSync(eye, target - eye, 1f, (_, props, t, _) =>
        {
            if (t <= 0.02f || t >= 0.98f) return;
            if (props == null
                || (props.SolidLayerMask & (CollisionProperties.Layers.StaticEnvironment | CollisionProperties.Layers.Terrain)) != 0)
                blocked = true;
        });
        _blockedFor = blocked ? _blockedFor + 0.25f : 0f;
        return !blocked;
    }


    private void _animate(in Entity entity, string clip)
    {
        if (clip != _clip)
        {
            _clip = clip;
            _driver.Reset();
        }
        _driver.Drive(entity, nameof(ConfrontBehavior), clip);
    }
}
