using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.joyce.components;
using engine.news;
using engine.quest;
using engine.quest.components;
using engine.tale;
using nogame.characters.citizen;
using nogame.modules.playerhover;
using nogame.modules.tale;
using static engine.Logger;

namespace nogame.testing;


/**
 * The player's side of a game test script (KAR-531; docs/roadmap/proposed/HEADLESS-GAME-SCRIPTS.md
 * §2.2): a script injects one of these events and this module carries it out. Inert unless a test
 * script runs in this process (TestDriverModule.ScriptPath).
 *
 *   test.player.teleport  "x,y,z"                      the walker or the ship is put there
 *   test.player.mode      "walk" / "drive"             reports test.player.mode.done "walk"/"drive"
 *   test.tale.talkTo      "offer:<type>" / "role:<r>" / "npc:<id>"
 *                                                      reports test.tale.talking "<npc id>"
 *   test.quest.arrive     -                            the player is put at the followed quest's goal
 *   test.tale.need        "<request type>"             the nearest NPC ready to talk that could ask it
 *                                                      gets the need; reports test.tale.needs "<npc id>"
 *
 * test.tale.need exists because a new game's NPCs have no needs yet (hunger 0.002-0.08 around the
 * start, against food_delivery's 0.35): without it no script could meet an offer.
 *
 * Whatever cannot be done pushes test.fail with the reason, so the script fails at once.
 */
public class TestVerbsModule : AModule
{
    public const string Teleport = "test.player.teleport";
    public const string Mode = "test.player.mode";
    public const string ModeDone = "test.player.mode.done";
    public const string TalkTo = "test.tale.talkTo";
    public const string Talking = "test.tale.talking";
    public const string Arrive = "test.quest.arrive";
    public const string Need = "test.tale.need";
    public const string Needs = "test.tale.needs";

    /** How far from the NPC the player is put to talk: well inside the 12 m conversation range. */
    public const float BesideNpc = 1.5f;

    /*
     * The mode the player is settled in, from MainPlayModule's own events: "walk", "drive", or
     * null while it boots or switches - when MainPlayModule rejects a switch request (it did,
     * 3 s after kickoff, while the ship was still being set up).
     */
    private string _settled;
    private string _wantedMode;


    protected override void OnModuleActivate()
    {
        if (string.IsNullOrEmpty(engine.testing.TestDriverModule.ScriptPath())) return;

        Subscribe(Teleport, ev => _engine.QueueMainThreadAction(() => _onTeleport(ev.Code)));
        Subscribe(Mode, ev => _engine.QueueMainThreadAction(() => _onMode(ev.Code)));
        Subscribe(TalkTo, ev => _engine.QueueMainThreadAction(() => _onTalkTo(ev.Code)));
        Subscribe(Arrive, ev => _engine.QueueMainThreadAction(_onArrive));
        Subscribe(Need, ev => _engine.QueueMainThreadAction(() => _onNeed(ev.Code)));
        Subscribe(MainPlayModule.EventTypeIsPersonActivated, _ => _engine.QueueMainThreadAction(() => _settle("walk")));
        Subscribe(MainPlayModule.EventTypeIsHoverActivated, _ => _engine.QueueMainThreadAction(() => _settle("drive")));
        Subscribe(MainPlayModule.EventTypeIsPersonDeactivated, _ => _engine.QueueMainThreadAction(() => _settle(null)));
        Subscribe(MainPlayModule.EventTypeIsHoverDeactivated, _ => _engine.QueueMainThreadAction(() => _settle(null)));
    }


    private static void _push(string type, string code) => I.Get<engine.news.EventQueue>().Push(new Event(type, code));

    private static void _fail(string reason)
    {
        Warning($"TestVerbsModule: {reason}");
        _push(engine.testing.TestDriverModule.EventTypeFail, reason);
    }


    /** "x,y,z" with invariant decimals; null when malformed. */
    public static Vector3? ParseVector(string code)
    {
        var parts = (code ?? "").Split(',');
        if (parts.Length != 3) return null;
        var v = new float[3];
        for (int i = 0; i < 3; ++i)
            if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return new Vector3(v[0], v[1], v[2]);
    }


    /** The walker is kinematic and follows its transform; the ship is dynamic and follows its body. */
    private bool _putPlayerAt(Vector3 position, out string reason)
    {
        reason = null;
        var ePlayer = _engine.Player.Value;
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (!ePlayer.IsAlive || gameState == null)
        {
            reason = "no player yet";
            return false;
        }

        if (gameState.PlayerEntity == 1)
        {
            I.Get<engine.joyce.TransformApi>().SetPosition(ePlayer, position);
        }
        else
        {
            var q = ePlayer.Has<Transform3>() ? ePlayer.Get<Transform3>().Rotation : Quaternion.Identity;
            _engine.BeamTo(position, q);
        }
        gameState.PlayerPosition = (engine.geom.SerializableVector3)position;
        return true;
    }


    private void _onTeleport(string code)
    {
        var v = ParseVector(code);
        if (v == null)
        {
            _fail($"{Teleport}: '{code}' is not x,y,z");
            return;
        }
        if (!_putPlayerAt(v.Value, out var reason)) _fail($"{Teleport}: {reason}");
    }


    private void _onMode(string code)
    {
        if (code != "walk" && code != "drive")
        {
            _fail($"{Mode}: '{code}' is neither walk nor drive");
            return;
        }
        _wantedMode = code;
        _driveMode();
    }


    private void _settle(string mode)
    {
        _settled = mode;
        _driveMode();
    }


    /** Logical thread. Asks for a switch only while the player is settled; reports when it is there. */
    private void _driveMode()
    {
        if (_wantedMode == null || _settled == null) return;
        if (_settled == _wantedMode)
        {
            _push(ModeDone, _wantedMode);
            _wantedMode = null;
            return;
        }
        _settled = null;   // switching from now on; the next Activated event settles it again
        _push(_wantedMode == "walk" ? MainPlayModule.EventTypeGetOutOfHover : MainPlayModule.EventTypeGetIntoHover, "");
    }


    /** Does <paramref name="npcId"/> answer the selector "offer:&lt;type&gt;", "role:&lt;role&gt;" or "npc:&lt;id&gt;"? */
    public static bool Matches(string selector, int npcId, Func<int, string> roleOf, Func<int, string> offerTypeOf)
    {
        int colon = (selector ?? "").IndexOf(':');
        if (colon <= 0) return false;
        string kind = selector[..colon], value = selector[(colon + 1)..];
        return kind switch
        {
            "npc" => int.TryParse(value, out int id) && id == npcId,
            "role" => roleOf(npcId) == value,
            "offer" => offerTypeOf(npcId) == value,
            _ => false
        };
    }


    private void _onTalkTo(string selector)
    {
        var tm = I.TryGet<TaleManager>();
        if (tm == null)
        {
            _fail($"{TalkTo}: no TaleManager");
            return;
        }
        if (!I.Get<nogame.modules.story.Narration>().MayConverse())
        {
            _fail($"{TalkTo}: narration does not allow a conversation now");
            return;
        }

        var now = TaleNarrationBindings.GameNow();
        Func<int, string> roleOf = id => tm.GetSchedule(id)?.Role;
        Func<int, string> offerTypeOf = id => tm.FindPlayerOffer(id, now)?.Type;

        Entity eNpc = default;
        TaleConversationBehavior conversation = null;
        int npcId = -1;
        var ready = new List<string>();
        foreach (var (id, e, b) in _readyNpcs())
        {
            ready.Add($"{id} {roleOf(id)}{(offerTypeOf(id) is { } o ? " offers " + o : "")}");
            if (!Matches(selector, id, roleOf, offerTypeOf)) continue;
            eNpc = e;
            conversation = b;
            npcId = id;
            break;
        }
        if (conversation == null)
        {
            // Say what there is: a script author needs it to pick a selector that can work.
            _fail($"{TalkTo}: no materialised NPC ready to talk matches '{selector}'; "
                  + $"{ready.Count} ready, {ready.Count(r => r.Contains(" offers "))} with an offer: "
                  + string.Join(", ", ready.OrderBy(r => r.Contains(" offers ") ? 0 : 1).Take(12)));
            return;
        }

        var at = eNpc.Get<Transform3ToWorld>().Matrix.Translation;
        if (!_putPlayerAt(at + new Vector3(BesideNpc, 0f, 0f), out var reason))
        {
            _fail($"{TalkTo}: {reason}");
            return;
        }

        // One frame later, so the player stands there when the conversation starts.
        _engine.QueueMainThreadAction(() =>
        {
            if (!eNpc.IsAlive)
            {
                _fail($"{TalkTo}: NPC {npcId} went away");
                return;
            }
            conversation.TriggerAction();
            if (TaleNarrationBindings.Session?.NpcId != npcId)
            {
                _fail($"{TalkTo}: NPC {npcId} did not start a conversation");
                return;
            }
            Trace($"TestVerbsModule: talking to NPC {npcId} ('{selector}').");
            _push(Talking, npcId.ToString());
        });
    }


    /** Materialised TALE NPCs with an active conversation behaviour, nearest to the player first. */
    private List<(int NpcId, Entity ENpc, TaleConversationBehavior Conversation)> _readyNpcs()
    {
        Vector3 player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
        var ready = new List<(int, Entity, TaleConversationBehavior, float)>();
        foreach (var (id, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (!e.IsAlive || !e.Has<Transform3ToWorld>() || !e.Has<engine.behave.components.Behavior>()) continue;
            if (e.Get<engine.behave.components.Behavior>().Provider is not TaleConversationBehavior b) continue;
            ready.Add((id, e, b, Vector3.DistanceSquared(e.Get<Transform3ToWorld>().Matrix.Translation, player)));
        }
        return ready.OrderBy(r => r.Item4).Select(r => (r.Item1, r.Item2, r.Item3)).ToList();
    }


    /** A value inside <paramref name="bound"/>, clearly so: a quarter above its minimum, below its maximum. */
    public static float NeedValue(PropertyBound bound)
    {
        float hi = bound.Max ?? 1f;
        if (bound.Min.HasValue) return Math.Min(bound.Min.Value + 0.25f, (bound.Min.Value + hi) / 2f);
        return bound.Max.HasValue ? bound.Max.Value / 2f : 0.5f;
    }


    /** Why a test cannot give an NPC this need honestly, or null when it can (property needs only). */
    public static string WhyNotMadeUp(PlayerRequestDefinition def)
    {
        if (def?.Need == null) return "the request has no need";
        if (def.IsTrustGated) return "it is trust-gated";
        if (def.Need.InTransit) return "it needs an NPC in transit";
        if (def.Need.Desperation != null) return "it needs desperation, computed from several properties";
        return null;
    }


    private void _onNeed(string type)
    {
        var tm = I.TryGet<TaleManager>();
        var def = tm?.PlayerRequests.Registry.Get(type);
        if (def == null)
        {
            _fail($"{Need}: no request type '{type}'");
            return;
        }
        if (WhyNotMadeUp(def) is { } why)
        {
            _fail($"{Need}: '{type}' cannot be given to an NPC by a test: {why}");
            return;
        }

        var now = TaleNarrationBindings.GameNow();
        int tried = 0;
        foreach (var (id, _, _) in _readyNpcs())
        {
            var npc = tm.GetSchedule(id);
            if (npc == null) continue;
            if (def.Need.Roles is { Count: > 0 } roles
                && !roles.Exists(r => string.Equals(r, npc.Role, StringComparison.OrdinalIgnoreCase))) continue;
            ++tried;

            npc.Properties ??= new Dictionary<string, float>();
            var before = new Dictionary<string, float?>();
            foreach (var (key, bound) in def.Need.Properties ?? new())
            {
                before[key] = npc.Properties.TryGetValue(key, out var v) ? v : null;
                npc.Properties[key] = NeedValue(bound);
            }

            if (tm.FindPlayerOffer(id, now)?.Type == type)
            {
                Trace($"TestVerbsModule: NPC {id} ({npc.Role}) now needs '{type}'.");
                _push(Needs, id.ToString());
                return;
            }

            // Not enough on its own (its storylet lowers the property, no pickup near it...): undo.
            foreach (var (key, v) in before)
            {
                if (v.HasValue) npc.Properties[key] = v.Value;
                else npc.Properties.Remove(key);
            }
        }
        _fail($"{Need}: no NPC ready to talk can ask '{type}' ({tried} of the right role tried)");
    }


    private void _onArrive()
    {
        var followed = I.TryGet<ISatnavService>()?.FollowedQuestId;
        var goals = _engine.GetEcsWorld().GetEntities().With<QuestGoal>().With<Transform3ToWorld>().AsEnumerable()
            .Where(e => e.IsAlive).ToList();
        var goal = goals.FirstOrDefault(e =>
        {
            var owner = e.Get<QuestGoal>().OwnerQuestEntity;
            return owner.IsAlive && owner.Has<QuestInfo>() && owner.Get<QuestInfo>().QuestId == followed;
        });
        if (!goal.IsAlive && goals.Count == 1) goal = goals[0];
        if (!goal.IsAlive)
        {
            _fail($"{Arrive}: no goal of the followed quest '{followed}' among {goals.Count} goal(s)");
            return;
        }

        var at = goal.Get<Transform3ToWorld>().Matrix.Translation;
        Trace($"TestVerbsModule: arriving at goal '{goal.Get<QuestGoal>().Name}' {at}.");
        if (!_putPlayerAt(at, out var reason)) _fail($"{Arrive}: {reason}");
    }
}
