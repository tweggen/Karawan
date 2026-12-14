using System;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.behave;
using engine.physics;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * TALE S4b T4 (KAR-548; plan §2.9): what a walking-up NPC does each frame - notice the player,
 * walk up on the walking floor, stop at talking distance and ask its part to talk; then stand,
 * facing the player, until the dialogue ends. It breaks off before talking when the player boards
 * the ship, is knocked out, gets away, is out of sight, another conversation starts, or it takes
 * too long; during the dialogue when the player walks off (the stander's 12 m) or boards the ship.
 */
public class WalkUpBehavior : ABehavior
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    public const float NoticeSeconds = 0.5f;
    public const float TalkDistance = 1.5f;
    public const float GiveUpDistance = 30f;
    public const float DialogueDistance = 12f;
    public const float TimeoutSeconds = 30f;
    public const float WalkSpeed = 1.6f;

    private readonly WalkUpStrategyPart _part;
    private readonly int _npcId;
    private readonly CharacterModelDescription _cmd;
    private readonly SightLine _sight = new();
    private float _floor = float.NaN;   // KAR-562: the floor under the last step

    private bool _placed;
    private Vector3 _position;
    private Quaternion _orientation = Quaternion.Identity;
    private float _elapsed;
    private AnimationDriver _driver;
    private string _clip;


    public WalkUpBehavior(WalkUpStrategyPart part, int npcId, CharacterModelDescription cmd)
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
            Vector3 from = gameState.PlayerPosition;
            float startDistance = ((from - _position) with { Y = 0f }).Length();
            Trace(_dc, $"NPC {_npcId} walk-up starts {startDistance:F1} m from the player, at {_position}.");
            // KAR-577: from a lane with no floor under it, the first step would sink it to the
            // street below - under the deck, out of the player's sight. It does not walk up.
            string nothing = PlayerApproach.StandsOnNothing(_position, entity);
            if (nothing != null)
            {
                Trace(_dc, $"NPC {_npcId} walk-up cannot start: {nothing}.");
                _part.BreakOff(ConfrontEvents.ReasonBlocked);
                return;
            }
        }

        Vector3 player = gameState.PlayerPosition;
        var toPlayer = (player - _position) with { Y = 0f };
        float distance = toPlayer.Length();
        _elapsed += dt;
        if (nogame.modules.fight.KnockoutModule.IsKnockedOut) { _part.BreakOff(ConfrontEvents.ReasonKnockout); return; }
        if (gameState.PlayerEntity != 1) { _part.BreakOff(ConfrontEvents.ReasonShip); return; }
        if (distance > 1e-3f) _face(toPlayer);

        string clip = _cmd.IdleAnimName;
        if (_part.Talking)
        {
            if (distance > DialogueDistance) { _part.BreakOff(ConfrontEvents.ReasonWalkedOff); return; }
        }
        else
        {
            if (distance > GiveUpDistance) { _part.BreakOff(ConfrontEvents.ReasonDistance); return; }
            if (_elapsed > TimeoutSeconds)
            {
                Trace(_dc, $"NPC {_npcId} walk-up times out {distance:F1} m from the player, at {_position}.");
                _part.BreakOff(ConfrontEvents.ReasonTimeout);
                return;
            }
            if (!WalkUpStrategyPart.MayTalk()) { _part.BreakOff(ConfrontEvents.ReasonBusy); return; }
            if (_elapsed >= NoticeSeconds)
            {
                if (distance > TalkDistance)
                {
                    if (!_sight.Check(_position, player, dt) && _sight.BlockedFor >= 1f)
                    {
                        Trace(_dc, $"NPC {_npcId} walk-up loses sight of the player {distance:F1} m away: {_sight.Blocker}.");
                        _part.BreakOff(ConfrontEvents.ReasonBlocked);
                        return;
                    }
                    // Into the range by 0.1 m (stepping exactly to it never arrives, KAR-546).
                    float step = MathF.Min(WalkSpeed * dt, distance - (TalkDistance - 0.1f));
                    var next = _position + Vector3.Normalize(toPlayer) * step;
                    // KAR-562: never step off a ledge - the floor below it is out of reach, and so is the player.
                    if (float.IsNaN(_floor)) _floor = PlayerApproach.FloorAt(_position, entity);
                    float nextFloor = PlayerApproach.FloorAt(next, entity);
                    if (PlayerApproach.IsLedge(_floor, nextFloor))
                    {
                        Trace(_dc, $"NPC {_npcId} walk-up stops at a ledge {distance:F1} m from the player: floor {_floor:F1} -> {nextFloor:F1} at {next}.");
                        _part.BreakOff(ConfrontEvents.ReasonBlocked);
                        return;
                    }
                    next.Y = nextFloor;
                    _floor = nextFloor;
                    _position = next;
                    clip = _cmd.WalkAnimName;
                }
                else
                {
                    _part.Talk();
                }
            }
        }

        I.Get<engine.joyce.TransformApi>().SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
        if (clip != _clip)
        {
            _clip = clip;
            _driver.Reset();
        }
        _driver.Drive(entity, nameof(WalkUpBehavior), clip);
    }


    private void _face(in Vector3 flat)
    {
        _orientation = Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(flat), Vector3.UnitY));
    }
}
