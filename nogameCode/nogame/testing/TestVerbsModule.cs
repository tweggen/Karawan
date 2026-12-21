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
using static nogame.testing.TestVerbs;

namespace nogame.testing;


/**
 * The player's side of a game test script (KAR-531; docs/roadmap/done/HEADLESS-GAME-SCRIPTS.md
 * §2.2): a script injects one of these events and this module carries it out. Inert unless a test
 * script runs in this process (TestDriverModule.ScriptPath).
 *
 *   test.player.teleport  "x,y,z"                      the walker or the ship is put there
 *   test.player.mode      "walk" / "drive"             reports test.player.inMode "walk"/"drive"
 *   test.tale.talkTo      "offer:<type>" / "role:<r>" / "npc:<id>"
 *                                                      reports test.tale.talking "<npc id>"
 *   test.quest.arrive     -                            the player is put at the followed quest's goal
 *   test.tale.need        "<request type>"             the nearest NPC ready to talk that could ask it
 *                                                      gets the need; reports test.tale.needs "<npc id>"
 *   test.tale.know        "<selector> <trust>"         the NPC knows the player at that trust (KAR-556)
 *   test.player.walkNear  "<selector> <metres>"        the player walks in to that distance of the NPC
 *   test.player.walkToRest "<metres>"                  the player walks in to the nearest polytope (KAR-591)
 *   test.player.restPoint -                            reports the saved rest point and the distance to it
 *   test.tale.pressure    "<subject> [by <a>] [tell <s>]"  declared pressure on the subject, told to a
 *                                                      speaker (KAR-557); reports test.tale.pressed
 *
 * test.tale.need exists because a new game's NPCs have no needs yet (hunger 0.002-0.08 around the
 * start, against food_delivery's 0.35): without it no script could meet an offer.
 *
 * Whatever cannot be done pushes test.fail with the reason, so the script fails at once.
 */
public class TestVerbsModule : AModule
{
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

        /*
         * Event handlers run on the logical thread, in the frame's event pass (Engine,
         * SubscriptionManager.Handle) - so the verbs act right there. Not through
         * QueueMainThreadAction: while a cluster generates that queue holds 500-700 actions, and
         * a test.quest.arrive waited in it past its script's 20 s.
         */
        _on(Teleport, _onTeleport);
        _on(Mode, _onMode);
        _on(TalkTo, _onTalkTo);
        _on(Arrive, _ => _onArrive());
        _on(Need, _onNeed);
        _on(Pair, _ => _onPair());
        _on(Approach, _onApproach);
        _on(Hud, _onHud);
        _on(Punch, _onPunch);
        _on(Dodge, _onDodge);
        _on(Block, _onBlock);
        _on(Touch, code =>
        {
            if (code != "on") { _fail($"{Touch}: code must be on, not '{code}'"); return; }
            engine.GlobalSettings.Set("debug.option.forceTouchInterface", "true");
            _push(TouchIs, "on");
        });
        _on(TouchButton, _onTouchButton);
        _on(LockOn, code =>
        {
            if (code == "state")
                _after(LockOnStateDelaySeconds, () =>
                {
                    int t = nogame.modules.fight.PlayerLockOn.TargetId;
                    _push(LockedOn, t >= 0 ? t.ToString() : "off");
                });
            else _onLockOn();
        });
        _on(Provoke, _onProvoke);
        _on(Traffic, _onTraffic);
        _on(Rackets, code =>
        {
            if (code != "off")
            {
                _fail($"{Rackets}: '{code}' - only 'off' is known");
                return;
            }
            I.Get<TaleManager>().Racket.Suspended = true;
            _push(RacketsAre, "off");
        });
        _on(ToggleMap, _ => _onToggleMap());
        _on(InFrontOfCar, _ => _inFrontOfCar(0, 0));
        _on(SetCash, _onSetCash);
        _on(Feet, _ => _onFeet());
        _on(Hold, _onHold);
        _on(Health, _onHealth);
        _on(Flasks, _onFlasks);
        _on(CameraDistance, _onCameraDistance);
        _on(AddCubes, _onAddCubes);
        _on(NearGang, code => _onNearGang(code == "make", 0f));
        _on(Click, _ => _onClick());
        _on(Opportunities, _onOpportunities);
        _on(Standing, _onStanding);
        _on(Know, _onKnow);
        _on(WalkNear, _onWalkNear);
        _on(WalkToRest, _onWalkToRest);
        _on(RestPoint, _ => _onRestPoint());
        _on(Pressure, _onPressure);
        _on(War, _onWar);
        _on(Side, _onSide);
        _on(Leak, _onLeak);
        _on(Away, _onAway);
        _on(Cluster, _onCluster);
        _on(Trust, _onTrust);
        Subscribe(MainPlayModule.EventTypeIsPersonActivated, _ => _settle("walk"));
        Subscribe(MainPlayModule.EventTypeIsHoverActivated, _ => _settle("drive"));
        Subscribe(MainPlayModule.EventTypeIsPersonDeactivated, _ => _settle(null));
        Subscribe(MainPlayModule.EventTypeIsHoverDeactivated, _ => _settle(null));
    }


    /** Subscribe to exactly <paramref name="type"/> - not to the events below it, as Subscribe does. */
    private void _on(string type, Action<string> handler)
        => Subscribe(type, ev => { if (ev.Type == type) handler(ev.Code); });


    /** Run <paramref name="action"/> once, in the next logical frame (not behind the action queue). */
    private void _nextFrame(Action action)
    {
        EventHandler<float> once = null;
        once = (_, _) =>
        {
            _engine.OnLogicalFrame -= once;
            try { action(); }
            catch (Exception e) { _fail($"test verb: {e.Message}"); }
        };
        _engine.OnLogicalFrame += once;
    }


    private static void _push(string type, string code) => I.Get<engine.news.EventQueue>().Push(new Event(type, code));

    private static void _fail(string reason)
    {
        Warning($"TestVerbsModule: {reason}");
        _push(engine.testing.TestDriverModule.EventTypeFail, reason);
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
        var v = ParseVector(code) ?? (code?.Trim() == NextCitySelector ? _nextCity() : _nearNpc(code));
        if (v == null)
        {
            _fail($"{Teleport}: '{code}' is neither x,y,z nor a selector of a known NPC");
            return;
        }
        int cluster = I.Get<engine.world.ClusterList>().GetClusterAt(v.Value)?.Index ?? -1;
        Trace(_dcVerbs, $"{Teleport} {code}: to {v.Value}, cluster {cluster}");
        if (!_putPlayerAt(v.Value, out var reason))
        {
            _fail($"{Teleport}: {reason}");
            return;
        }
        _arrivedAt(v.Value, cluster, 0f);
    }


    /** KAR-567: report the teleport once the player is there (the beam is a queued action). */
    private void _arrivedAt(Vector3 target, int cluster, float waited)
    {
        var now = _playerPosition();
        bool there = now is { } p && Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(target.X, target.Z)) <= TeleportArrivedMetres;
        if (!there)
        {
            if (waited >= TeleportWaitSeconds)
            {
                _fail($"{Teleport}: the player is at {now}, not at {target}, after {waited:F0} s");
                return;
            }
            _after(0.25f, () => _arrivedAt(target, cluster, waited + 0.25f));
            return;
        }
        Trace(_dcVerbs, $"{Teleport}: there after {waited:F2} s, cluster {cluster}");
        _push(Teleported, cluster.ToString());
    }


    /** Where the player's entity is now (the ship's body or the walker's transform). */
    private Vector3? _playerPosition()
    {
        if (!_engine.Player.TryGet(out var ePlayer) || !ePlayer.IsAlive || !ePlayer.Has<Transform3ToWorld>()) return null;
        return ePlayer.Get<Transform3ToWorld>().Matrix.Translation;
    }


    /**
     * KAR-566 (S6-a): 40 m from the NPC a selector names, toward its city's centre. Read from the
     * schedule, not the entity: after a trip the NPC is not materialised yet. Only "npc:<id>" and the
     * last-picked selectors ("known", ...) name an NPC without its entity.
     */
    private Vector3? _nearNpc(string selector)
    {
        var tm = I.TryGet<TaleManager>();
        var resolved = _resolveSelector(selector);
        if (tm == null || resolved == null || !resolved.StartsWith("npc:")
            || !int.TryParse(resolved[4..], out int id)) return null;
        var npc = tm.GetSchedule(id);
        if (npc == null) return null;
        var at = tm.GetWorldPosition(id, TaleNarrationBindings.GameNow());
        var city = I.Get<engine.world.ClusterList>().GetCluster(npc.ClusterIndex);
        return TowardCentre(at, city?.Pos ?? at, 40f);
    }


    /** KAR-567 (S6-b): above the centre of the nearest city other than the player's. */
    private Vector3? _nextCity()
    {
        var clusters = I.Get<engine.world.ClusterList>();
        Vector3 player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
        int current = clusters.GetClusterAt(player)?.Index ?? -1;
        var list = clusters.GetClusterList();
        int next = NearestOtherCity(list.Select(c => (c.Index, c.Pos)), player, current);
        var city = list.FirstOrDefault(c => c.Index == next);
        if (city == null) return null;
        Trace(_dcVerbs, $"{Teleport} {NextCitySelector}: from cluster {current} to {next} ({city.Name}) at {city.Pos}");
        return new Vector3(city.Pos.X, city.Pos.Y + CityArrivalHeight, city.Pos.Z);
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


    /** KAR-554: the scan around the player, reported; the sources go to the trace. */
    private void _onOpportunities(string code)
    {
        if (code == "surfaced")
        {
            var surfacing = I.TryGet<TaleManager>()?.Surfacing.Current ?? engine.tale.SurfacingReading.Empty;
            Trace(_dcVerbs, $"{Opportunities} (surfaced): {surfacing.ToLogLine()}");
            _push(OpportunitiesFound, SurfacingCode(surfacing));
            return;
        }
        bool bySchedule = code == "schedule";
        var reading = OpportunityProbe.NearPlayer(_engine, bySchedule);
        Trace(_dcVerbs, $"{Opportunities}{(bySchedule ? " (schedule)" : "")}: {reading.ToLogLine()}");
        foreach (var o in reading.Items)
            Trace(_dcVerbs, $"  {o.Kind} @ {o.Distance:F1} m: {o.Source}");
        _push(OpportunitiesFound, OpportunityCode(reading));
    }


    private void _onTalkTo(string selector)
    {
        selector = _resolveSelector(selector) ?? selector;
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
        Action conversation = null;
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
        _nextFrame(() =>
        {
            if (!eNpc.IsAlive)
            {
                _fail($"{TalkTo}: NPC {npcId} went away");
                return;
            }
            conversation();
            if (TaleNarrationBindings.Session?.NpcId != npcId)
            {
                _fail($"{TalkTo}: NPC {npcId} did not start a conversation");
                return;
            }
            Trace($"TestVerbsModule: talking to NPC {npcId} ('{selector}').");
            _push(Talking, npcId.ToString());
        });
    }


    /**
     * Materialised TALE NPCs the player can talk to now, nearest first, with what starts the
     * conversation: one standing outdoors (TaleConversationBehavior) or walking (TaleWalkBehavior -
     * KAR-533: a lift_home passenger is always one, it needs an NPC in transit).
     */
    private List<(int NpcId, Entity ENpc, Action Conversation)> _readyNpcs()
    {
        Vector3 player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
        var ready = new List<(int, Entity, Action, float)>();
        foreach (var (id, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (!e.IsAlive || !e.Has<Transform3ToWorld>() || !e.Has<engine.behave.components.Behavior>()) continue;
            Action talk = e.Get<engine.behave.components.Behavior>().Provider switch
            {
                TaleConversationBehavior standing => standing.TriggerAction,
                TaleWalkBehavior walking => walking.TriggerAction,
                _ => null
            };
            if (talk == null) continue;
            ready.Add((id, e, talk, Vector3.DistanceSquared(e.Get<Transform3ToWorld>().Matrix.Translation, player)));
        }
        // Inside the player's fragment first: a jump there loads nothing new (TestVerbs.SameFragment).
        return ready
            .OrderBy(r => SameFragment(player, r.Item2.Get<Transform3ToWorld>().Matrix.Translation,
                engine.world.MetaGen.FragmentSize) ? 0 : 1)
            .ThenBy(r => r.Item4)
            .Select(r => (r.Item1, r.Item2, r.Item3)).ToList();
    }


    private void _onNeed(string type)
    {
        if (_tryNeed(type) is { } failure) _fail(failure);
    }


    /** Null when an NPC now needs <paramref name="type"/>; else why not. */
    private string _tryNeed(string type)
    {
        var tm = I.TryGet<TaleManager>();
        var def = tm?.PlayerRequests.Registry.Get(type);
        if (def == null) return $"{Need}: no request type '{type}'";
        if (WhyNotMadeUp(def) is { } why) return $"{Need}: '{type}' cannot be given to an NPC by a test: {why}";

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
                _lastNeed = id;
                _push(Needs, id.ToString());
                return null;
            }

            // Not enough on its own (its storylet lowers the property, no pickup near it...): undo.
            foreach (var (key, v) in before)
            {
                if (v.HasValue) npc.Properties[key] = v.Value;
                else npc.Properties.Remove(key);
            }
        }
        return $"{Need}: no NPC ready to talk can ask '{type}' ({tried} of the right role tried)";
    }


    /*
     * KAR-529: a crowd of two. A first, alone in range (it subscribes first); then the player
     * steps beside B, which becomes the best candidate while A stays in range.
     */
    private void _onPair()
    {
        float waited = 0f;
        bool held = false;
        if (_tryPair()) return;
        EventHandler<float> retry = null;
        retry = (_, dt) =>
        {
            float before = waited;
            waited += dt;
            if ((int)waited == (int)before) return;   // once a second
            if (_tryPair())
            {
                _engine.OnLogicalFrame -= retry;
            }
            else if (!held && waited >= PairWaitSeconds / 2f)
            {
                held = _holdAPair();   // made-up state: two ready NPCs stand still for the test
            }
            else if (waited >= PairWaitSeconds)
            {
                _engine.OnLogicalFrame -= retry;
                _fail($"{Pair}: no two standing NPCs ready to talk lie {PairMin}-{PairMax} m apart (waited {waited:F0} s)");
            }
        };
        _engine.OnLogicalFrame += retry;
    }


    /**
     * KAR-573: no two standing NPCs at a pair's distance - hold two ready ones (walking or
     * standing) that are, so they stand where they are (TaleEntityStrategy.HoldForTest).
     */
    private bool _holdAPair()
    {
        var ready = new List<(int Id, Vector3 Pos, nogame.characters.citizen.TaleEntityStrategy Tes)>();
        foreach (var (id, e, _) in _readyNpcs())
        {
            if (e.Has<engine.behave.components.Strategy>()
                && e.Get<engine.behave.components.Strategy>().EntityStrategy is nogame.characters.citizen.TaleEntityStrategy tes)
                ready.Add((id, e.Get<Transform3ToWorld>().Matrix.Translation, tes));
        }
        foreach (var a in ready)
        foreach (var b in ready)
        {
            if (a.Id == b.Id) continue;
            float d = Vector3.Distance(a.Pos with { Y = 0f }, b.Pos with { Y = 0f });
            // Inside the band by a margin: a walker moves a little before it stops.
            if (d < PairMin + 1f || d > PairMax - 1f) continue;
            a.Tes.HoldForTest(PairHoldSeconds);
            b.Tes.HoldForTest(PairHoldSeconds);
            Warning($"TestVerbsModule: {Pair} - no standing pair, NPCs {a.Id} and {b.Id} ({d:F1} m apart) held standing (test state).");
            return true;
        }
        return false;
    }


    private bool _tryPair()
    {
        var standing = new List<(int Id, Vector3 Pos)>();
        foreach (var (id, e, talk) in _readyNpcs())
        {
            if (e.Get<engine.behave.components.Behavior>().Provider is not TaleConversationBehavior) continue;
            standing.Add((id, e.Get<Transform3ToWorld>().Matrix.Translation));
        }
        foreach (var a in standing)
        foreach (var b in standing)
        {
            if (a.Id == b.Id) continue;
            float d = Vector3.Distance(a.Pos with { Y = 0f }, b.Pos with { Y = 0f });
            if (d < PairMin || d > PairMax) continue;
            var away = Vector3.Normalize((a.Pos - b.Pos) with { Y = 0f });
            var nearA = a.Pos + away * PairFirstOffset(d);   // B 13 m away: out of range
            var nearB = b.Pos - away * 2f;                     // A d - 2 <= 10.5 m away: in range
            if (!_putPlayerAt(nearA, out var reason))
            {
                _fail($"{Pair}: {reason}");
                return true;
            }
            _after(1f, () =>
            {
                if (!_putPlayerAt(nearB, out var r2)) { _fail($"{Pair}: {r2}"); return; }
                _after(1f, () => _push(PairReady, $"{a.Id},{b.Id}"));
            });
            return true;
        }
        return false;
    }


    private void _onClick()
    {
        var showing = nogame.tools.ANearbyBehavior.ShowingPrompt();
        if (showing is not { } s || !s.Marker.Has<engine.behave.components.Clickable>())
        {
            _fail($"{Click}: no prompt shows");
            return;
        }
        int clicked = s.Poi.IsAlive && s.Poi.Has<engine.tale.components.TaleNpcId>()
            ? s.Poi.Get<engine.tale.components.TaleNpcId>().NpcId : -1;
        var factory = s.Marker.Get<engine.behave.components.Clickable>().ClickEventFactory;
        var cev = factory?.Invoke(s.Marker, new engine.news.Event(engine.news.Event.INPUT_MOUSE_PRESSED, ""), Vector2.Zero);
        if (cev == null)
        {
            _fail($"{Click}: the prompt makes no event");
            return;
        }
        _push(cev.Type, cev.Code);
        _after(0.5f, () =>
        {
            int talking = TaleNarrationBindings.Session?.NpcId ?? -1;
            if (talking != clicked)
            {
                _fail($"{Click}: clicked NPC {clicked}'s prompt, the conversation is with NPC {talking}");
                return;
            }
            _push(Talking, talking.ToString());
        });
    }


    /*
     * KAR-541: NPCs ready to talk that answer the selector and are not fighting or in a
     * confrontation cooldown; for a fighting role only if requireFighter.
     */
    private (int Id, Entity E, NpcSchedule Npc)? _pickForFight(string selector, bool requireFighter)
    {
        var tm = I.TryGet<TaleManager>();
        var roles = I.TryGet<RoleRegistry>();
        if (tm == null || roles == null) return null;
        var now = TaleNarrationBindings.GameNow();
        Func<int, string> roleOf = id => tm.GetSchedule(id)?.Role;
        Func<int, string> offerTypeOf = id => tm.FindPlayerOffer(id, now)?.Type;
        (int, Entity, NpcSchedule)? walking = null;
        foreach (var (id, e, _) in _readyNpcs())
        {
            if (!Matches(selector, id, roleOf, offerTypeOf)) continue;
            var npc = tm.GetSchedule(id);
            if (npc == null) continue;
            if (tm.Confrontations.IsActive(id) || tm.Confrontations.InCooldown(id, now)) continue;
            if (requireFighter && !_brawler(npc)) continue;
            var at = e.Get<Transform3ToWorld>().Matrix.Translation;
            // KAR-588: a second NPC to make police near it, and not in a gang (a gang member's fight calls its gang).
            if (selector == PoliceMakeSelector
                && (npc.GroupId >= 0 && tm.GetGroup(npc.ClusterIndex, npc.GroupId)?.Type == FightStyles.GangGroupType
                    || _deputyNear(id, at) < 0)) continue;
            bool backed = selector.StartsWith("backed:");
            // KAR-547: a fight of one is one with no groupmate in backup range - else T3 brings
            // company the script does not expect, and the company holds the fight book.
            if (!backed && _anyMateNear(npc, at, ConfrontationRules.BackupRange + 5f)) continue;
            // Alone: the player's punch must reach this NPC, not one standing beside it. (Not for
            // backed: no punch there, and its mate is the one standing beside it.)
            bool crowded = false;
            foreach (var (oid, oe) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
                if (oid != id && oe.IsAlive && oe.Has<Transform3ToWorld>()
                    && Vector3.Distance(oe.Get<Transform3ToWorld>().Matrix.Translation, at) < 2.5f) crowded = true;
            if (crowded && !backed) continue;
            // backed:<role> (KAR-547): a groupmate ready (standing or walking) within backup range.
            // backed:make (KAR-548): measured, gang membership differs between runs - in one CI run
            // no fighter had a ready groupmate within 20 m. Then any ready NPC near it joins its
            // group (declared test state, in _provoke).
            if (backed && _readyMateOf(npc, at) == null
                && !(selector == "backed:make" && npc.GroupId >= 0 && _nearestReadyOther(id, at) >= 0)) continue;
            // A level spot: the punch has no more vertical tolerance than this. Measured: some
            // NPCs stand up to a metre below the walking floor the player stands on (KAR-544),
            // and the player's hand then passes over their collider.
            if (!requireFighter && MathF.Abs(at.Y - _walkingFloorAt(at, e)) > LevelTolerance) continue;
            // A standing NPC first: a walker moves on while the player walks up.
            if (e.Get<engine.behave.components.Behavior>().Provider is TaleConversationBehavior) return (id, e, npc);
            walking ??= (id, e, npc);
        }
        return walking;
    }


    /** For a failing pick: the ready fighters, grouped ones, and the nearest ready mate of each. */
    private string _fightersSeen()
    {
        var tm = I.Get<TaleManager>();
        var roles = I.Get<RoleRegistry>();
        var ready = _readyNpcs();
        var now = TaleNarrationBindings.GameNow();
        var sb = new System.Text.StringBuilder($"ready {ready.Count}; fighters:");
        foreach (var (id, e, _) in ready)
        {
            var n = tm.GetSchedule(id);
            if (n == null || !_brawler(n)) continue;
            var mates = tm.GetGroupmates(id);
            var at = e.Get<Transform3ToWorld>().Matrix.Translation;
            float nearest = float.PositiveInfinity;
            foreach (var (oid, oe, _) in ready)
                if (mates.Contains(oid)) nearest = MathF.Min(nearest, Vector3.Distance(oe.Get<Transform3ToWorld>().Matrix.Translation, at));
            string state = tm.Confrontations.IsActive(id) ? " fighting" : tm.Confrontations.InCooldown(id, now) ? " cooling" : "";
            sb.Append($" {id}/{n.Role}/g{n.GroupId}/mate{(float.IsInfinity(nearest) ? "-" : nearest.ToString("F0"))}{state}");
        }
        return sb.ToString();
    }


    /** The nearest ready NPC other than <paramref name="self"/> within 15 m, not fighting or cooling down; -1 if none. */
    private int _nearestReadyOther(int self, Vector3 at)
    {
        var tm = I.Get<TaleManager>();
        var now = TaleNarrationBindings.GameNow();
        int best = -1;
        float bestD = 15f;
        foreach (var (id, e, _) in _readyNpcs())
        {
            if (id == self || tm.Confrontations.IsActive(id) || tm.Confrontations.InCooldown(id, now)) continue;
            float d = Vector3.Distance(e.Get<Transform3ToWorld>().Matrix.Translation, at);
            if (d < bestD) { bestD = d; best = id; }
        }
        return best;
    }


    /** Whether a materialised groupmate of <paramref name="npc"/> is within <paramref name="range"/>. */
    private bool _anyMateNear(NpcSchedule npc, Vector3 at, float range)
    {
        var mates = I.Get<TaleManager>().GetGroupmates(npc.NpcId);
        if (mates.Count == 0) return false;
        foreach (var (id, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
            if (e.IsAlive && e.Has<Transform3ToWorld>() && mates.Contains(id)
                && Vector3.Distance(e.Get<Transform3ToWorld>().Matrix.Translation, at) < range) return true;
        return false;
    }


    /** A groupmate of <paramref name="npc"/>, ready to talk, within backup range of <paramref name="at"/>. */
    private NpcSchedule _readyMateOf(NpcSchedule npc, Vector3 at)
    {
        var tm = I.Get<TaleManager>();
        var mates = new HashSet<int>(tm.GetGroupmates(npc.NpcId));
        if (mates.Count == 0) return null;
        var now = TaleNarrationBindings.GameNow();
        foreach (var (id, e, _) in _readyNpcs())
            if (mates.Contains(id) && !tm.Confrontations.InCooldown(id, now)
                && Vector3.Distance(e.Get<Transform3ToWorld>().Matrix.Translation, at) < ConfrontationRules.BackupRange - 5f)
                return tm.GetSchedule(id);
        return null;
    }


    private static float _walkingFloorAt(Vector3 at, Entity self)
    {
        float terrain = I.Get<engine.world.MetaGen>().Loader.GetWalkingHeightAt(at);
        float? surface = engine.physics.HoverSurfaceProbe.SurfaceBelow(I.Get<engine.physics.API>(), at, self);
        return engine.physics.HoverSurfaceProbe.WalkingFloorHeight(terrain, surface);
    }


    private static void _pinFear(NpcSchedule npc)
    {
        npc.Properties ??= new Dictionary<string, float>();
        npc.Properties["fear"] = PinnedFear;
    }


    /**
     * KAR-562: from <paramref name="npcAt"/>, the direction to stand <paramref name="distance"/> away
     * in, so the NPC can walk straight to the player: no ledge on the line and a clear sight line.
     * The direction toward the player first, then turning away from it in 45-degree steps. CI once
     * stood the player across a 3.8 m ledge from a gang member, which walked off it and lost sight.
     * Falls back to the direction toward the player, with a warning, when no direction is clear.
     */
    private static Vector3 _approachDirection(Vector3 npcAt, Vector3 player, float distance, Entity npc)
    {
        if (_clearApproach(npcAt, player, distance, npc, out var dir, out var why)) return dir;
        Warning($"TestVerbsModule: no clear straight walk to the NPC at {npcAt} from any side ({why}); standing toward the player.");
        return dir;
    }


    /**
     * The search behind <see cref="_approachDirection"/>: true and the direction when one is clear,
     * else false, the direction toward the player and why the first try was not clear. KAR-577: an
     * NPC standing on nothing (a lane with no floor under it) is clear from no side.
     */
    private static bool _clearApproach(Vector3 npcAt, Vector3 player, float distance, Entity npc,
        out Vector3 direction, out string firstWhy)
    {
        var toward = (player - npcAt) with { Y = 0f };
        toward = toward.LengthSquared() > 1e-4f ? Vector3.Normalize(toward) : Vector3.UnitX;
        string first = null;
        foreach (int k in new[] { 0, 1, -1, 2, -2, 3, -3, 4 })
        {
            var dir = Vector3.Transform(toward, Quaternion.CreateFromAxisAngle(Vector3.UnitY, k * MathF.PI / 4f));
            var stand = npcAt + dir * distance;
            string why = PlayerApproach.LedgeOnTheWay(npcAt, stand, npc);
            if (why == null)
            {
                stand.Y = _walkingFloorAt(stand with { Y = npcAt.Y }, npc);
                why = PlayerApproach.SightBlocker(npcAt, stand);
            }
            if (why == null)
            {
                if (k != 0) Trace(_dcVerbs, $"stand {k * 45} degrees round the NPC (toward the player: {first})");
                direction = dir;
                firstWhy = null;
                return true;
            }
            first ??= why;
        }
        direction = toward;
        firstWhy = first;
        return false;
    }


    /** Walk the player to <paramref name="stand"/>, facing <paramref name="look"/>, then run <paramref name="then"/>. */
    private void _walkTo(Vector3 stand, Vector3 look, Action then)
    {
        nogame.modules.fight.PlayerStaminaModule.RefillForTests();   // KAR-592: no script depends on stamina
        var gameState = TaleNarrationBindings.TryGetGameState();
        var path = WalkInPath(gameState?.PlayerPosition ?? stand, stand, WalkInDistance, WalkInFrames);
        var face = (look - stand) with { Y = 0f };
        var q = face.LengthSquared() > 1e-6f
            ? Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(face), Vector3.UnitY))
            : Quaternion.Identity;
        if (!_putPlayerAt(path[0], out var why)) { _fail($"walk: {why}"); return; }
        int step = 1;
        EventHandler<float> walk = null;
        walk = (_, _) =>
        {
            var ePlayer = _engine.Player.Value;
            if (ePlayer.IsAlive) I.Get<engine.joyce.TransformApi>().SetRotation(ePlayer, q);
            if (step < path.Count && _putPlayerAt(path[step], out _))
            {
                ++step;
                return;
            }
            _engine.OnLogicalFrame -= walk;
            try { then(); }
            catch (Exception e) { _fail($"walk: {e.Message}"); }
        };
        _engine.OnLogicalFrame += walk;
    }


    private void _onApproach(string selector)
    {
        var pick = _pickForFight(selector, requireFighter: false);
        if (pick is not { } p)
        {
            _fail($"{Approach}: no NPC ready to talk matches '{selector}' (or all are fighting / cooling down)");
            return;
        }
        var at = p.E.Get<Transform3ToWorld>().Matrix.Translation;
        if (selector == PoliceMakeSelector)
        {
            int deputy = _deputyNear(p.Id, at);
            if (I.Get<TaleManager>().GetSchedule(deputy) is not { } d)
            {
                _fail($"{Approach}: {PoliceMakeSelector} - the second NPC near NPC {p.Id} is gone");
                return;
            }
            Warning($"TestVerbsModule: {Approach} {PoliceMakeSelector} - NPCs {p.Id} ({p.Npc.Role}) and {deputy} ({d.Role}) are police officers now (test state).");
            p.Npc.Role = FightStyles.PoliceRole;
            d.Role = FightStyles.PoliceRole;
        }
        if (I.Get<TaleManager>().FightStyleOf(p.Npc) != null)
        {
            _pinFear(p.Npc);
            // KAR-590: full TALE health, so its fight health starts at the style's 500 exactly (FightHealthRules).
            p.Npc.Properties["health"] = 1f;
        }
        var player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? at;
        var away = _approachDirection(at, player, PunchReach, p.E);
        _approached = p.E;
        _approachedNpcId = p.Id;
        _walkTo(at + away * PunchReach, at, () => _push(Approached, p.Id.ToString()));
    }


    /** KAR-588 (police:make): the nearest ready NPC between DeputyMinDistance and DeputyMaxDistance of <paramref name="at"/>, not fighting or cooling down; -1 if none. */
    private int _deputyNear(int self, Vector3 at)
    {
        var tm = I.Get<TaleManager>();
        var now = TaleNarrationBindings.GameNow();
        int best = -1;
        float bestD = DeputyMaxDistance;
        foreach (var (id, e, _) in _readyNpcs())
        {
            if (id == self || tm.Confrontations.IsActive(id) || tm.Confrontations.InCooldown(id, now)) continue;
            float d = Vector3.Distance(e.Get<Transform3ToWorld>().Matrix.Translation, at);
            if (d >= DeputyMinDistance && d < bestD) { bestD = d; best = id; }
        }
        return best;
    }


    /** KAR-590: report what the fight HUD shows over an NPC (TestVerbs.Hud). */
    private void _onHud(string code)
    {
        int npcId = -1;
        if (code != null && code.StartsWith("npc:")) int.TryParse(code[4..], out npcId);
        else if (_approached.IsAlive && _approached.Has<engine.tale.components.TaleNpcId>())
            npcId = _approached.Get<engine.tale.components.TaleNpcId>().NpcId;
        else npcId = _approachedNpcId;   // KAR-611: killed - its body is gone, the HUD is asked about it all the same
        var hud = nogame.modules.fight.FightHudModule.Current;
        if (hud == null)
        {
            _fail($"{Hud}: no fight HUD runs");
            return;
        }
        string you = hud.PlayerBarGauge is { } g ? g.ToString() : "none";
        _push(HudIs, hud.TryRead(npcId, out var text, out var gauge, out var value, out var max)
            ? $"{npcId}|{text}|{value:F0}/{max:F0}|{gauge}|you {you}"
            : $"{npcId}|none|you {you}");
    }


    /** The NPC test.tale.need gave a need last (the selector "need"); -1 before. */
    private int _lastNeed = -1;


    /**
     * KAR-556: the nearest materialised NPC that answers <paramref name="selector"/> (Matches' kinds,
     * or "need"), or null.
     */
    private (int Id, Entity E, NpcSchedule Npc)? _materialised(string selector, ISet<int> exclude = null)
    {
        var tm = I.TryGet<TaleManager>();
        if (tm == null) return null;
        selector = _resolveSelector(selector);
        if (selector == null) return null;
        var now = TaleNarrationBindings.GameNow();
        Func<int, string> roleOf = id => tm.GetSchedule(id)?.Role;
        Func<int, string> offerTypeOf = id => tm.FindPlayerOffer(id, now)?.Type;
        Vector3 player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
        (int, Entity, NpcSchedule)? best = null;
        float bestSq = float.MaxValue;
        foreach (var (id, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (!e.IsAlive || !e.Has<Transform3ToWorld>()) continue;
            if (exclude != null && exclude.Contains(id)) continue;
            if (exclude != null && exclude.Contains(id)) continue;
            if (!Matches(selector, id, roleOf, offerTypeOf)) continue;
            var npc = tm.GetSchedule(id);
            if (npc == null) continue;
            float dSq = Vector3.DistanceSquared(e.Get<Transform3ToWorld>().Matrix.Translation, player);
            if (dSq < bestSq) { bestSq = dSq; best = (id, e, npc); }
        }
        return best;
    }


    private int _lastKnown = -1;
    private int _lastTold = -1;
    private int _lastAsker = -1;

    /** KAR-565: the NPC the running request quest follows (a fight's target), read from its entity; -1 if none. */
    private int _fightTarget()
    {
        foreach (var e in _engine.GetEcsWorld().GetEntities().With<nogame.quests.Request.RequestQuestData>().AsEnumerable())
        {
            var data = e.Get<nogame.quests.Request.RequestQuestData>();
            if (data.HasTarget) return data.TargetNpcId;
        }
        return -1;
    }

    private int _lastRival = -1;


    /** "need", "known" and "told" name the NPC a verb picked last ("npc:&lt;id&gt;"); null if none was. */
    private string _resolveSelector(string selector)
    {
        int id = selector switch
        {
            LastNeedSelector => _lastNeed,
            LastKnownSelector => _lastKnown,
            LastToldSelector => _lastTold,
            LastAskerSelector => _lastAsker,
            LastRivalSelector => _lastRival,
            FightTargetSelector => _fightTarget(),
            _ => int.MinValue
        };
        if (id == int.MinValue) return selector;
        return id < 0 ? null : $"npc:{id}";
    }


    /** KAR-557 (S5-d): test.tale.pressure - declared pressure, and who has heard of it. */
    private void _onPressure(string code)
    {
        if (!TryParsePressure(code, out var subjectSel, out var bySel, out var tellSel))
        {
            _fail($"{Pressure}: '{code}' is not \"<subject> [by <aggressor>] [tell <speaker>]\"");
            return;
        }
        var tm = I.Get<TaleManager>();
        if (_materialised(subjectSel) is not { } subject)
        {
            _fail($"{Pressure}: no materialised NPC matches '{subjectSel}'");
            return;
        }
        var taken = new HashSet<int> { subject.Id };
        NpcSchedule aggressor = null;
        if (bySel != null)
        {
            if (_materialised(bySel, taken) is not { } a)
            {
                _fail($"{Pressure}: no materialised NPC other than {subject.Id} matches '{bySel}'");
                return;
            }
            aggressor = a.Npc;
            taken.Add(a.Id);
        }

        int speakerId = -1;
        if (tellSel != null)
        {
            string sel = _resolveSelector(tellSel);
            var now0 = TaleNarrationBindings.GameNow();
            Func<int, string> roleOf = id => tm.GetSchedule(id)?.Role;
            Func<int, string> offerTypeOf = id => tm.FindPlayerOffer(id, now0)?.Type;
            var narration = I.Get<engine.narration.NarrationManager>();
            foreach (var (id, _, _) in _readyNpcs())
            {
                if (taken.Contains(id) || sel == null || !Matches(sel, id, roleOf, offerTypeOf)) continue;
                if (offerTypeOf(id) != null) continue;   // its own offer would come first
                var storylet = tm.GetCurrentStorylet(id);
                if (storylet == null) continue;
                // Its conversation must be able to tell the rumour (not a flavour script without one).
                string script = TaleNarrationBindings.ResolveScript(storylet, roleOf(id));
                if (!narration.ScriptHasNode(script, "rumour_pressure")) continue;
                speakerId = id;
                break;
            }
            if (speakerId < 0)
            {
                _fail($"{Pressure}: no NPC ready to talk, other than {string.Join(",", taken)}, matches '{tellSel}' with a script that tells rumours");
                return;
            }
            var speaker = tm.GetSchedule(speakerId);
            speaker.Trust ??= new Dictionary<int, float>();
            speaker.Trust[subject.Id] = RumourChoice.TrustToKnow;
            _lastTold = speakerId;
        }

        var record = new PressureRecord(subject.Npc.ClusterIndex, aggressor?.NpcId ?? -1, aggressor?.GroupId ?? -1,
            subject.Id, subject.Npc.GroupId, "demand_protection", TaleNarrationBindings.GameNow());
        tm.Pressure.Add(record);
        Trace(_dcVerbs, $"{Pressure}: NPC {subject.Id} pressed by {record.AggressorNpcId}, told to {speakerId}");
        _push(Pressed, $"{subject.Id}:{speakerId}");
    }


    /** KAR-563: does the NPC keep out of fights (no grudge, no hitting back)? KAR-585: no fight style at all. */
    private static bool _peaceful(NpcSchedule npc) =>
        npc != null && I.Get<TaleManager>().FightStyleOf(npc) == null;


    /**
     * KAR-585: a fighter the fight scripts can rely on - one that fights (its fight style: group type,
     * then role) and whose fear stops it from starting one, as S4b's scripts expect (_pinFear). Police
     * start whatever their fear (owner D2); scripts that want police name them (tale-police).
     */
    private static bool _brawler(NpcSchedule npc) =>
        I.Get<TaleManager>().FightStyleOf(npc) is { StartsDespiteFear: false };


    /** KAR-563: an NPC ready to talk, matching the selector (peaceful if asked), whose script has the node; -1 if none. */
    private int _readyWithNode(string selector, ISet<int> exclude, string node, bool peaceful = true)
    {
        var tm = I.Get<TaleManager>();
        string sel = _resolveSelector(selector);
        if (sel == null) return -1;
        var now = TaleNarrationBindings.GameNow();
        Func<int, string> roleOf = id => tm.GetSchedule(id)?.Role;
        Func<int, string> offerTypeOf = id => tm.FindPlayerOffer(id, now)?.Type;
        var narration = I.Get<engine.narration.NarrationManager>();
        foreach (var (id, _, _) in _readyNpcs())
        {
            if (exclude.Contains(id) || !Matches(sel, id, roleOf, offerTypeOf)) continue;
            var npc = tm.GetSchedule(id);
            if (npc == null || (peaceful && !_peaceful(npc))) continue;
            var storylet = tm.GetCurrentStorylet(id);
            if (storylet == null) continue;
            if (!narration.ScriptHasNode(TaleNarrationBindings.ResolveScript(storylet, npc.Role), node)) continue;
            return id;
        }
        return -1;
    }


    /** KAR-563: the materialised peaceful NPC of the cluster nearest to <paramref name="toId"/>, not excluded; -1 if none. */
    private int _nearestPeaceful(int toId, ISet<int> exclude)
    {
        var tm = I.Get<TaleManager>();
        var to = tm.GetSchedule(toId);
        Vector3? at = null;
        var materialised = nogame.tools.NpcLabels.MaterialisedNpcs(_engine).ToList();
        foreach (var (id, e) in materialised)
            if (id == toId && e.IsAlive && e.Has<Transform3ToWorld>()) at = e.Get<Transform3ToWorld>().Matrix.Translation;
        if (to == null || at == null) return -1;
        int best = -1;
        float bestSq = float.MaxValue;
        foreach (var (id, e) in materialised)
        {
            if (exclude.Contains(id) || !e.IsAlive || !e.Has<Transform3ToWorld>()) continue;
            var npc = tm.GetSchedule(id);
            if (npc == null || npc.ClusterIndex != to.ClusterIndex || !_peaceful(npc)) continue;
            float dSq = Vector3.DistanceSquared(e.Get<Transform3ToWorld>().Matrix.Translation, at.Value);
            if (dSq < bestSq) { bestSq = dSq; best = id; }
        }
        return best;
    }


    /** KAR-563 (S5-e): test.tale.war - declared war between two new groups, and what the player is to each. */
    private void _onWar(string code)
    {
        if (!TryParsePair(code, out var askerSel, out var rivalSel))
        {
            _fail($"{War}: '{code}' is not \"<asker> <rival>\"");
            return;
        }
        var tm = I.Get<TaleManager>();
        var taken = new HashSet<int>();
        // KAR-564: the asker may fight (a drive's raider is a drifter); a grudge is the rival's matter.
        int asker = _readyWithNode(askerSel, taken, "offer_side_pay", peaceful: false);
        if (asker < 0)
        {
            _fail($"{War}: no NPC ready to talk with a take-sides script matches '{askerSel}'");
            return;
        }
        taken.Add(asker);
        int rival = _readyWithNode(rivalSel, taken, "sided_against");
        if (rival < 0 || tm.GetSchedule(rival).ClusterIndex != tm.GetSchedule(asker).ClusterIndex)
        {
            _fail($"{War}: no peaceful NPC ready to talk in NPC {asker}'s cluster, with a script that says it found out, matches '{rivalSel}'");
            return;
        }
        taken.Add(rival);
        int askerMate = _nearestPeaceful(asker, taken);
        if (askerMate >= 0) taken.Add(askerMate);
        int rivalMate = _nearestPeaceful(rival, taken);
        if (askerMate < 0 || rivalMate < 0)
        {
            _fail($"{War}: no second peaceful NPC near {asker} or {rival} to make a group of two");
            return;
        }

        var now = TaleNarrationBindings.GameNow();
        int cluster = tm.GetSchedule(asker).ClusterIndex;
        var (a, b) = tm.DeclareWar(cluster, new[] { asker, askerMate }, new[] { rival, rivalMate }, "trade", now);
        // KAR-564: the rival's hangout far enough from the asker that a drive there is a drive.
        int theirPlace = tm.MoveHangoutAway(cluster, b, tm.GetWorldPosition(asker, now), WarHangoutDistance);
        foreach (var (id, trust) in new[] { (asker, 0.35f), (askerMate, 0.29f), (rival, 0.29f), (rivalMate, 0.29f) })
        {
            var npc = tm.GetSchedule(id);
            tm.ApplyPlayerTrust(npc, trust - PlayerTrust.Get(npc));
        }
        _lastAsker = asker;
        _lastRival = rival;
        Trace(_dcVerbs, $"{War}: group {a} [{asker},{askerMate}] at war with group {b} [{rival},{rivalMate}], their place {theirPlace}");
        _push(WarReady, $"{asker},{rival}");
    }


    /** KAR-563: test.tale.side - fix the take-sides ask an NPC makes (a test override, never saved). */
    private void _onSide(string code)
    {
        if (!TryParsePair(code, out var selector, out var type) || I.Get<TaleManager>().PlayerRequests.Registry.Get(type) is not { IsTakeSides: true })
        {
            _fail($"{Side}: '{code}' is not \"<selector> <take-sides type>\"");
            return;
        }
        if (_materialised(selector) is not { } p)
        {
            _fail($"{Side}: no materialised NPC matches '{selector}'");
            return;
        }
        I.Get<TaleManager>().PlayerRequests.SideOverride[p.Id] = type;
        _push(SideIs, $"{p.Id}:{type}");
    }


    /** KAR-563: test.tale.leak - the asker's secret leaks now (the game reports tale.side.foundOut). */
    private void _onLeak(string code)
    {
        var tm = I.Get<TaleManager>();
        if (_materialised(code) is not { } p)
        {
            _fail($"{Leak}: no materialised NPC matches '{code}'");
            return;
        }
        var now = TaleNarrationBindings.GameNow();
        if (!SideRules.HoldsSecret(p.Npc, now))
        {
            _fail($"{Leak}: NPC {p.Id} holds no secret of the player's (did the player take its side?)");
            return;
        }
        int rival = tm.GetRival(p.Npc.ClusterIndex, p.Npc.GroupId, now);
        if (rival < 0)
        {
            _fail($"{Leak}: NPC {p.Id}'s group {p.Npc.GroupId} is at war with nobody now");
            return;
        }
        tm.FoundOut(p.Npc, rival, now);
    }


    /**
     * KAR-556 (S5-c): test.tale.know - declared state, through the one writer of Trust[-1] (rule
     * 6da1a279). Without a time: a stranger then starts exactly at FirstContact, not from hearsay, so the
     * trust is the one asked for - and the write does not restart a city's away clock (S6-a).
     * KAR-566: with a count, the selected NPC's group and then its city's nearest NPCs too.
     */
    private void _onKnow(string code)
    {
        if (!TryParseKnow(code, out var selector, out float trust, out int count) || trust < 0f || trust > 1f)
        {
            _fail($"{Know}: '{code}' is not \"<selector> <trust 0..1> [count]\"");
            return;
        }
        if (_materialised(selector) is not { } p)
        {
            _fail($"{Know}: no materialised NPC matches '{selector}'");
            return;
        }
        var tm = I.Get<TaleManager>();
        var who = new List<NpcSchedule> { p.Npc };
        if (count > 1)
        {
            var gameNow = TaleNarrationBindings.GameNow();
            var group = tm.GetGroup(p.Npc.ClusterIndex, p.Npc.GroupId);
            if (group == null || group.MemberIds.Count < 2)
            {
                /*
                 * KAR-567 (S6-b): "on one group" - Connected needs two members who know the player.
                 * Whether the NPC has a group differs between runs (rule c024cefd), so without one of
                 * two it forms one with its nearest NPC: declared test state.
                 */
                var at0 = tm.GetWorldPosition(p.Id, gameNow);
                var mate = tm.GetNpcsInCluster(p.Npc.ClusterIndex)
                    .Where(n => n.NpcId != p.Id)
                    .OrderBy(n => Vector3.DistanceSquared(tm.GetWorldPosition(n.NpcId, gameNow), at0))
                    .ThenBy(n => n.NpcId)
                    .FirstOrDefault();
                if (mate == null)
                {
                    _fail($"{Know}: NPC {p.Id} has no group and no other NPC in cluster {p.Npc.ClusterIndex} to form one");
                    return;
                }
                int gid = tm.DeclareGroup(p.Npc.ClusterIndex, new[] { p.Id, mate.NpcId }, "social");
                Warning($"TestVerbsModule: {Know} - NPC {p.Id} and NPC {mate.NpcId} form group {gid} (test state).");
                group = tm.GetGroup(p.Npc.ClusterIndex, gid);
            }
            if (group != null)
            {
                foreach (int id in group.MemberIds.OrderBy(id => id))
                {
                    if (who.Count >= count) break;
                    if (id != p.Id && tm.GetSchedule(id) is { } member) who.Add(member);
                }
            }
            if (who.Count < count)
            {
                var at = tm.GetWorldPosition(p.Id, gameNow);
                foreach (var other in tm.GetNpcsInCluster(p.Npc.ClusterIndex)
                             .Where(n => who.All(w => w.NpcId != n.NpcId))
                             .OrderBy(n => Vector3.DistanceSquared(tm.GetWorldPosition(n.NpcId, gameNow), at))
                             .ThenBy(n => n.NpcId)
                             .Take(count - who.Count))
                {
                    who.Add(other);
                }
            }
            if (who.Count < count)
            {
                _fail($"{Know}: only {who.Count} NPCs in cluster {p.Npc.ClusterIndex}, {count} asked");
                return;
            }
        }
        _lastKnown = p.Id;
        foreach (var npc in who)
        {
            // A stranger counts from FirstContact: ApplyPlayerTrust starts the entry there (no gameNow, no hearsay).
            float now = tm.ApplyPlayerTrust(npc, trust - PlayerTrust.Get(npc));
            Trace(_dcVerbs, $"{Know}: NPC {npc.NpcId} trusts the player {now:F2}");
            _push(Knows, FormattableString.Invariant($"{npc.NpcId}:{now:F2}"));
        }
    }


    /** KAR-566 (S6-a): test.tale.trust - reads an NPC's trust in the player, writes nothing. */
    private void _onTrust(string code)
    {
        var tm = I.TryGet<TaleManager>();
        if (tm == null || _materialised(code?.Trim()) is not { } p)
        {
            _fail($"{Trust}: no materialised NPC matches '{code}'");
            return;
        }
        string value = PlayerTrust.Knows(p.Npc)
            ? FormattableString.Invariant($"{PlayerTrust.Get(p.Npc):F2}") : "-";
        _push(TrustIs, $"{p.Id}:{value}");
    }


    /** KAR-566 (S6-a): test.tale.away - declared state: a city's away stamp moves back. */
    private void _onAway(string code)
    {
        var tm = I.TryGet<TaleManager>();
        if (tm == null || !TryParseAway(code, out float days, out int cluster))
        {
            _fail($"{Away}: no TaleManager, or '{code}' is not \"<days> [cluster]\"");
            return;
        }
        var left = tm.GetPlayerLeftCities();
        if (cluster < 0)
        {
            if (left.Count == 0)
            {
                _fail($"{Away}: the player has left no city");
                return;
            }
            cluster = left.OrderByDescending(c => c.LeftAt).First().ClusterIndex;
        }
        if (tm.GetPlayerLeftAt(cluster) is not { } at)
        {
            _fail($"{Away}: the player is not away from cluster {cluster}");
            return;
        }
        var moved = at - TimeSpan.FromDays(days);
        tm.SetPlayerLeftAt(cluster, moved);
        // KAR-567: what the city heard of the player before the leave is as old as the leave.
        int aged = tm.AgePlayerHearsay(cluster, TimeSpan.FromDays(days));
        Trace(_dcVerbs, $"{Away}: the hearsay of {aged} NPCs of cluster {cluster} is {days} game days older");
        double awayDays = (TaleNarrationBindings.GameNow() - moved).TotalDays;
        Trace(_dcVerbs, $"{Away}: cluster {cluster} left at {moved}, {awayDays:F1} game days ago");
        _push(AwayIs, FormattableString.Invariant($"{cluster} {awayDays:F1}"));
    }


    /** KAR-566 (S6-a): test.tale.cluster - the player's city and its measured standing level. */
    private void _onCluster(string code)
    {
        if (!TryParseCluster(code, out bool left, out bool? wantPopulated))
        {
            _fail($"{Cluster}: '{code}' is not \"[here|left] [populated|depopulated]\"");
            return;
        }
        _clusterWhen(left, wantPopulated, 0f);
    }


    /** How many NPCs of the city have only heard of the player, firmly enough to count toward Recognised (S2). */
    private static int _heardCount(TaleManager tm, int cluster)
    {
        var now = TaleNarrationBindings.GameNow();
        var t = tm.StandingThresholds;
        return tm.GetNpcsInCluster(cluster).Count(n => !PlayerTrust.Knows(n) && n.Hearsay is { } h
            && h.WeightAt(now) >= t.RecognisedHeardWeight && Math.Abs(h.Regard) >= t.RecognisedHeardRegard);
    }


    /** KAR-567: report the city (here, or the one left last), once it is in the wanted state. */
    private void _clusterWhen(bool left, bool? wantPopulated, float waited)
    {
        var tm = I.TryGet<TaleManager>();
        int cluster;
        if (left)
        {
            cluster = tm?.GetPlayerLeftCities().OrderByDescending(c => c.LeftAt).Select(c => c.ClusterIndex)
                .DefaultIfEmpty(-1).First() ?? -1;
        }
        else
        {
            Vector3 player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
            cluster = I.Get<engine.world.ClusterList>().GetClusterAt(player)?.Index ?? -1;
        }
        bool populated = tm != null && cluster >= 0 && tm.IsClusterPopulated(cluster);
        int resident = tm != null && cluster >= 0 ? tm.Residency.ResidentCount(cluster) : 0;
        if (wantPopulated is { } want && populated != want && waited < ClusterWaitSeconds)
        {
            // What keeps it populated (or not): its resident fragments - depopulate needs none for 60 s.
            if ((int)waited % 10 == 0)
                Trace(_dcVerbs, $"{Cluster} ({(left ? "left" : "here")}): cluster {cluster} populated {populated}, {resident} resident fragments, waiting {waited:F0} s");
            _after(1f, () => _clusterWhen(left, wantPopulated, waited + 1f));
            return;
        }
        var reading = populated ? tm.GetPlayerStanding(cluster, TaleNarrationBindings.GameNow()) : (StandingReading?)null;
        StandingLevel? level = reading?.Level;
        // What the level is read from: known (enter/stay, trust or hearsay), groups (enter/stay), favours, rivals.
        Trace(_dcVerbs, $"{Cluster} ({(left ? "left" : "here")}): {ClusterCode(cluster, level)}, {resident} resident fragments, "
            + $"after {waited:F0} s{(reading is { } r ? $", {r.Inputs}, {_heardCount(tm, cluster)} heard of the player" : "")}");
        _push(ClusterIs, ClusterCode(cluster, level));
    }


    /** KAR-556: test.player.walkNear - the player walks in to a distance of an NPC, facing it. */
    private void _onWalkNear(string code)
    {
        if (!TryParseSelectorNumber(code, out var selector, out float metres) || metres < 0.5f)
        {
            _fail($"{WalkNear}: '{code}' is not \"<selector> <metres>\"");
            return;
        }
        if (_materialised(selector) is not { } p)
        {
            _fail($"{WalkNear}: no materialised NPC matches '{selector}'");
            return;
        }
        var at = p.E.Get<Transform3ToWorld>().Matrix.Translation;
        var player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? at;
        var away = _approachDirection(at, player, metres, p.E);
        _walkTo(at + away * metres, at, () => _push(WalkedNear, p.Id.ToString()));
    }


    /** KAR-591: walk in to the nearest polytope placed so far, on the floor, facing its ball. */
    private void _onWalkToRest(string code)
    {
        if (!float.TryParse(code, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float metres) || metres < 0.5f
            || metres > nogame.modules.fight.RestPoints.Reach)
        {
            _fail($"{WalkToRest}: '{code}' is no distance between 0.5 and {nogame.modules.fight.RestPoints.Reach} m");
            return;
        }
        var player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
        if (nogame.modules.fight.RestPoints.Nearest(player) is not { } rest)
        {
            _fail($"{WalkToRest}: no polytope has been placed yet");
            return;
        }
        /*
         * KAR-613: walk in with the ball AHEAD of the camera, as a player walks up to it. "E"
         * goes to the best-scored prompt, and the score weights what is in front of the camera
         * (ANearbyBehavior: x0.5 ahead, x2 behind). Approached from the player's side, the ball
         * could end up behind the camera, and an NPC three metres ahead took the "E" - it had
         * stood on terrain that rose over the block, metres higher, until the terrain was kept
         * below the city.
         */
        var camForward = I.Get<engine.news.EmissionContext>().CameraForward with { Y = 0f };
        var toward = camForward.LengthSquared() > 1e-4f
            ? -Vector3.Normalize(camForward)
            : ((Vector3)player - rest.Stand) with { Y = 0f };
        toward = toward.LengthSquared() > 1e-4f ? Vector3.Normalize(toward) : Vector3.UnitX;
        var stand = rest.Stand + toward * metres;
        var ePlayer = _engine.Player.Value;
        stand.Y = _walkingFloorAt(stand, ePlayer);
        Trace(_dcVerbs, $"{WalkToRest}: to {stand}, {metres} m from the ball of {rest.Id} at {rest.Stand}.");
        _walkTo(stand, rest.Stand, () => _push(WalkedToRest, rest.Id));
    }


    /** KAR-591: the saved rest point, and how far the player stands from its ball. */
    private void _onRestPoint()
    {
        var gameState = TaleNarrationBindings.TryGetGameState();
        var saved = gameState?.LastRestPoint;
        if (saved == null)
        {
            _push(RestPointIs, "none");
            return;
        }
        string id = nogame.modules.fight.RestPoints.IdOf(saved);
        Vector3 stand = nogame.modules.fight.RestPoints.PlacedStand(id) ?? (Vector3)saved.Stand;
        float d = (((Vector3)gameState.PlayerPosition - stand) with { Y = 0f }).Length();
        Trace(_dcVerbs, $"{RestPoint}: {id}, ball at {stand}, player at {(Vector3)gameState.PlayerPosition}, {d:F2} m.");
        _push(RestPointIs, $"{id}|{d.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}");
    }


    /** KAR-555: the standing override (test.player.standing). */
    private void _onStanding(string code)
    {
        var tm = I.TryGet<TaleManager>();
        if (tm == null || !TryParseStanding(code, out var level))
        {
            _fail($"{Standing}: no TaleManager, or '{code}' is no standing level");
            return;
        }
        tm.StandingOverride = level;
        Trace(_dcVerbs, $"{Standing}: {(level is { } l ? engine.tale.PlayerStandingLevel.Name(l) : "measured")}");
        _push(StandingIs, level is { } v ? engine.tale.PlayerStandingLevel.Name(v) : "measured");
    }


    /**
     * KAR-573: every visible materialised TALE NPC's feet against the floor below it - the built
     * surface (as the walking player stands on), else the terrain walking height. The worst are
     * traced with what the NPC is doing, so a sunk NPC says where its height came from.
     */
    private void _onFeet()
    {
        var physics = I.Get<engine.physics.API>();
        var loader = I.Get<engine.world.MetaGen>().Loader;
        var tm = I.Get<TaleManager>();
        var rows = new List<(float Offset, string Text)>();
        foreach (var (npcId, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (!e.IsAlive || !e.Has<Transform3ToWorld>()) continue;
            var t = e.Get<Transform3ToWorld>();
            if (!t.IsVisible) continue;   // indoors: hidden on purpose
            var feet = t.Matrix.Translation;
            /*
             * The floor: the walking height of the lowest pedestrian lane within reach (KAR-580),
             * else of the nearest one - the same source every routed walk takes its heights
             * from - else the built surface
             * under the NPC (a ray from above that starts inside a building is no floor: hits at
             * its very start are ignored), else the terrain.
             */
            float? laneFloor = null;
            var cursorTask = I.TryGet<builtin.modules.satnav.desc.NavMap>()?.TopCluster
                ?.TryCreateCursor(feet, engine.navigation.TransportationType.Pedestrian);
            if (cursorTask is { IsCompletedSuccessfully: true } && cursorTask.Result is { } cur && !cur.IsNil() && cur.Lane != null)
            {
                /*
                 * KAR-580: the lowest of the lanes the NPC may be walking, not just the nearest
                 * - near a corner the nearest can be the other edge's (TestVerbs.LowestLaneFloor).
                 */
                var near = new List<builtin.modules.satnav.desc.NavLane>();
                /*
                 * A wide query and the plan filter in LowestLaneFloor: GetLanesNear's box is cut
                 * at the cluster's mid height (its TXWTODO), so a box as small as the reach
                 * misses every lane more than that above or below it.
                 */
                cur.Cluster?.Content?.GetLanesNear(feet, 50f, near);
                near.Add(cur.Lane);
                laneFloor = TestVerbs.LowestLaneFloor(near, feet, TestVerbs.LaneReach);
                if (laneFloor == null)
                {
                    var w = builtin.modules.satnav.PedestrianRoute.EndWaypointFor(cur.Lane, feet);
                    if (Vector2.Distance(new(w.X, w.Z), new(feet.X, feet.Z)) < 1e-3f) laneFloor = w.Y;
                }
            }
            float? surface = null;
            {
                var origin = feet with { Y = feet.Y + 3f };
                float closest = float.MaxValue;
                physics.RayCastSync(origin, -Vector3.UnitY, 33f, (cRef, props, dist, _) =>
                {
                    bool st = cRef.Mobility is BepuPhysics.Collidables.CollidableMobility.Static
                        or BepuPhysics.Collidables.CollidableMobility.Kinematic;
                    if (dist > 0.05f && dist < closest && engine.physics.HoverSurfaceProbe.IsProbeSurface(props, st, e))
                        closest = dist;
                });
                if (closest != float.MaxValue) surface = origin.Y - closest;
            }
            float floor = laneFloor ?? engine.physics.HoverSurfaceProbe.WalkingFloorHeight(
                loader.GetWalkingHeightAt(feet), surface);
            string floorKind = laneFloor != null ? "lane" : surface != null ? "built" : "terrain";
            float offset = feet.Y - floor;
            string part = e.Has<engine.behave.components.Strategy>()
                && e.Get<engine.behave.components.Strategy>().EntityStrategy is nogame.characters.citizen.TaleEntityStrategy tes
                ? tes.ActivePartName : "?";
            var npc = tm.GetSchedule(npcId);
            var loc = npc == null ? null : tm.GetSpatialModel(npc.ClusterIndex)?.GetLocation(npc.CurrentLocationId);
            rows.Add((offset, $"NPC {npcId} {npc?.Role} part {part} at {feet} floor {floor:F2} "
                + $"({floorKind}; surface {surface?.ToString("F2") ?? "-"}) offset {offset:F2}; location {npc?.CurrentLocationId} "
                + $"{loc?.Type} entry {loc?.EntryPositionFor(npcId)}, storylet {tm.GetCurrentStorylet(npcId)?.Id}"));
        }
        foreach (var r in rows.OrderBy(r => r.Offset).Take(8))
            Trace(_dcVerbs, $"{Feet}: {r.Text}");
        string code = FeetCode(rows.Select(r => r.Offset).ToList());
        Trace(_dcVerbs, $"{Feet}: {code}");
        _push(FeetMeasured, code);
    }


    private void _onSetCash(string code)
    {
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState == null || !int.TryParse(code, out int cash) || cash < 0)
        {
            _fail($"{SetCash}: no game state, or '{code}' is no cash amount");
            return;
        }
        gameState.Cash = cash;
        _push(CashIs, cash.ToString());
    }


    private void _onHealth(string code)
    {
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState == null)
        {
            _fail($"{Health}: no game state");
            return;
        }
        if (!string.IsNullOrEmpty(code))
        {
            if (!int.TryParse(code, out int health) || health < 0)
            {
                _fail($"{Health}: '{code}' is no health value");
                return;
            }
            gameState.Health = health;
            nogame.modules.fight.KnockoutModule.ForgetHit();   // KAR-596: report only hits after this
        }
        // KAR-596: and what last took health, so a script that lost some says by what.
        var lastHit = nogame.modules.fight.KnockoutModule.LastHit;
        Trace(_dcVerbs, $"{Health}: {gameState.Health} at {(Vector3)gameState.PlayerPosition}, "
            + $"last hit: {(lastHit is { } h ? engine.tale.KnockoutCause.ForLog(h) : "none noted")}");
        _push(HealthIs, gameState.Health.ToString());
    }


    private void _onCameraDistance(string code)
    {
        float min = 0f, max = float.MaxValue;
        if (!string.IsNullOrWhiteSpace(code))
        {
            var parts = code.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out min)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out max))
            {
                _fail($"{CameraDistance}: '{code}' is not \"<min> <max>\"");
                return;
            }
        }
        _cameraDistanceWithin(min, max, 0f);
    }


    private void _cameraDistanceWithin(float min, float max, float waited)
    {
        float? d = _cameraDistance();
        bool settled = d is { } dd && dd >= min && dd <= max;
        if (!settled && waited < CameraSettleSeconds)
        {
            _after(0.25f, () => _cameraDistanceWithin(min, max, waited + 0.25f));
            return;
        }
        Trace(_dcVerbs, $"{CameraDistance}: {(d is { } x ? x.ToString("F2", CultureInfo.InvariantCulture) : "none")} m after {waited:F2} s (wanted {min}..{max}).");
        _push(CameraDistanceIs, d is { } v ? v.ToString("F1", CultureInfo.InvariantCulture) : "none");
    }


    /** The play camera's straight-line distance to the player, or null without either. */
    private float? _cameraDistance()
    {
        if (!_engine.Camera.TryGet(out var eCamera) || !_engine.Player.TryGet(out var ePlayer)
            || !eCamera.IsAlive || !ePlayer.IsAlive
            || !eCamera.Has<Transform3ToWorld>() || !ePlayer.Has<Transform3ToWorld>())
            return null;
        return Vector3.Distance(eCamera.Get<Transform3ToWorld>().Matrix.Translation,
            ePlayer.Get<Transform3ToWorld>().Matrix.Translation);
    }


    private void _onFlasks(string code)
    {
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState == null)
        {
            _fail($"{Flasks}: no game state");
            return;
        }
        _push(FlasksAre, $"{gameState.FlaskCharges}/{gameState.FlaskMax}");
    }


    private void _onAddCubes(string code)
    {
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState == null)
        {
            _fail($"{AddCubes}: no game state");
            return;
        }
        if (!int.TryParse(code, out int n) || n <= 0)
        {
            _fail($"{AddCubes}: '{code}' is no positive number of cubes");
            return;
        }
        for (int i = 0; i < n; ++i) nogame.modules.fight.FlaskModule.CollectCubes(gameState);
        Trace(_dcVerbs, $"{AddCubes}: {n} cubes, now {gameState.NumberCubes}, flasks {gameState.FlaskCharges}/{gameState.FlaskMax}.");
        _push(CubesAre, gameState.NumberCubes.ToString());
    }


    /** For a failing pick: the player's cluster's groups by type, with their members' roles. */
    private string _groupCensus()
    {
        var tm = I.Get<TaleManager>();
        var player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
        int cluster = -1;
        foreach (var (id, e, _) in _readyNpcs()) { cluster = tm.GetSchedule(id)?.ClusterIndex ?? -1; if (cluster >= 0) break; }
        if (cluster < 0) return "no cluster";
        var sb = new System.Text.StringBuilder($"cluster {cluster}:");
        foreach (var g in tm.CopyGroupTable(cluster).Values.OrderBy(g => g.Type))
        {
            var members = g.MemberIds.Select(tm.GetSchedule).Where(n => n != null).ToList();
            float w = members.Count > 0 ? members.Average(n => n.Properties?.GetValueOrDefault("wealth") ?? 0f) : 0f;
            float m = members.Count > 0 ? members.Average(n => n.Properties?.GetValueOrDefault("morality") ?? 0f) : 0f;
            sb.Append($" [{g.Type} n={members.Count} w={w:F2} m={m:F2} {string.Join("/", members.GroupBy(n => n.Role).Select(x => $"{x.Key}{x.Count()}"))}]");
        }
        return sb.ToString();
    }


    /** KAR-548: a gang member the racket's driver will send - see TestVerbs.NearGang. */
    private void _onNearGang(bool make, float waited)
    {
        var tm = I.Get<TaleManager>();
        var roles = I.Get<RoleRegistry>();
        var now = TaleNarrationBindings.GameNow();
        var ready = _readyNpcs();
        (int Id, Entity E, NpcSchedule Npc)? pick = null;
        int fighters = 0, grouped = 0, gangs = 0, free = 0, due = 0, alone = 0, grudged = 0, unreachable = 0;
        var types = new SortedSet<string>();
        var playerNow = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? Vector3.Zero;
        string unreachableWhy = null;
        foreach (var (id, e, _) in ready)
        {
            var npc = tm.GetSchedule(id);
            if (npc == null || !_brawler(npc)) continue;
            ++fighters;
            if (npc.GroupId < 0) continue;
            ++grouped;
            string type = tm.GetGroup(npc.ClusterIndex, npc.GroupId)?.Type ?? "(none)";
            types.Add(type);
            // "make" (declared test state, like provoke): the test makes this fighter's group a
            // criminal one. Every city has a gang (KAR-549), but no ready, lone fighter of it need
            // stand near the player in time, and the racket script's part 2 needs a second gang.
            if (type != "criminal" && !make) continue;
            ++gangs;
            if (tm.Confrontations.IsActive(id) || tm.Confrontations.InCooldown(id, now)) continue;
            ++free;
            var status = tm.GetGroupRacket(npc.ClusterIndex, npc.GroupId, now);
            if (!(RacketRules.OfferDue(status) || status == RacketStatus.Refused)) continue;
            if (tm.Racket.ApproachedToday(npc.ClusterIndex, npc.GroupId, now)) continue;
            ++due;
            var at = e.Get<Transform3ToWorld>().Matrix.Translation;
            // No other gang member near it: it is the nearest the driver can send. And nobody
            // near it holds a grudge against the player (KAR-559): the driver sends a grudge
            // before a racket offer - an NPC the ship knocked over in part 1 did, fought the
            // player and took a fifth of the cash before the offer came.
            bool crowded = false;
            foreach (var (oid, oe) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
            {
                if (oid == id || !oe.IsAlive || !oe.Has<Transform3ToWorld>()) continue;
                var o = tm.GetSchedule(oid);
                if (o == null) continue;
                float d = Vector3.Distance(oe.Get<Transform3ToWorld>().Matrix.Translation, at);
                if (d < NearGangGrudgeFree && ConfrontationRules.HoldsGrudge(o, tm.FightStyleOf(o)))
                {
                    ++grudged;
                    crowded = true;
                    break;
                }
                if (o.GroupId < 0) continue;
                if (d < NearGangIsolation
                    && tm.GetGroup(o.ClusterIndex, o.GroupId)?.Type == "criminal") { crowded = true; break; }
            }
            if (crowded) continue;
            ++alone;
            // KAR-577: and one that can walk straight up to where the player will stand. CI sent
            // one standing on a lane with nothing under it; it sank to the street below and lost
            // sight of the player at once.
            if (!_clearApproach(at, playerNow, NearGangDistance, e, out _, out var why))
            {
                ++unreachable;
                unreachableWhy ??= $"NPC {id}: {why}";
                Trace(_dcVerbs, $"{NearGang}: NPC {id} at {at} cannot walk up from any side: {why}.");
                continue;
            }
            pick = (id, e, npc);
            break;
        }
        if (pick is { } made && make)
        {
            var g = tm.GetGroup(made.Npc.ClusterIndex, made.Npc.GroupId);
            if (g != null && g.Type != "criminal")
            {
                Warning($"TestVerbsModule: {NearGang} make - group {made.Npc.GroupId} ({g.Type}) of NPC {made.Id} made criminal (test state).");
                g.Type = "criminal";
            }
        }
        if (pick is not { } p)
        {
            if (waited < ProvokeWaitSeconds) { _after(1f, () => _onNearGang(make, waited + 1f)); return; }
            _fail($"{NearGang}: no ready fighting member of a criminal group, alone, with its racket due, after {ProvokeWaitSeconds} s; "
                  + $"ready {ready.Count}, fighters {fighters}, grouped {grouped} ({string.Join(",", types)}), in gangs {gangs}, not fighting {free}, due {due}, near a grudge {grudged}, alone {alone}, no straight walk {unreachable} ({unreachableWhy}); "
                  + $"the cluster's groups: {_groupCensus()}");
            return;
        }
        _pinFear(p.Npc);
        // KAR-609: it stands where it was checked. Walking on, it started its walk-up elsewhere
        // and met a rising step on a line the check never tried.
        if (p.E.Has<engine.behave.components.Strategy>()
            && p.E.Get<engine.behave.components.Strategy>().EntityStrategy is nogame.characters.citizen.TaleEntityStrategy held)
            held.HoldForTest(HoldSeconds);
        var target = p.E.Get<Transform3ToWorld>().Matrix.Translation;
        var player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? target;
        var away = _approachDirection(target, player, NearGangDistance, p.E);
        _walkTo(target + away * NearGangDistance, target, () =>
        {
            _traceWalkUpLine(NearGang, p.Id, p.E);
            _push(GangNear, p.Id.ToString());
        });
    }


    /**
     * KAR-609: once the player stands, is the NPC's straight walk to the player still clear - the
     * line its walk-up will take? A warning when not, so a walk-up that ends "blocked" names why.
     */
    private static void _traceWalkUpLine(string verb, int id, Entity npc)
    {
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState == null || !npc.IsAlive || !npc.Has<Transform3ToWorld>()) return;
        var at = npc.Get<Transform3ToWorld>().Matrix.Translation;
        Vector3 player = gameState.PlayerPosition;
        string why = PlayerApproach.LedgeOnTheWay(at, player, npc);
        float d = ((player - at) with { Y = 0f }).Length();
        if (why != null)
            Warning($"TestVerbsModule: {verb}: NPC {id} at {at}, {d:F1} m from the player, has no straight walk up: {why}.");
        else
            Trace(_dcVerbs, $"{verb}: NPC {id} at {at}, {d:F1} m from the player, walks straight up.");
    }


    /** KAR-576: test.player.inFrontOfCar - into the way of a moving car (TestVerbs.InFrontOfCar). */
    private void _inFrontOfCar(int tries, int waited)
    {
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState == null || !_engine.Player.Value.IsAlive) { _fail($"{InFrontOfCar}: no walking player"); return; }
        var player = (Vector3)gameState.PlayerPosition;
        var carType = typeof(nogame.characters.car3.Behavior);
        Entity best = default;
        float bestDistance = 150f;
        int cars = 0;
        foreach (var e in _engine.GetEcsWorld().GetEntities()
                     .With<engine.behave.components.Behavior>().With<Transform3ToWorld>().AsEnumerable())
        {
            if (!e.IsAlive || e.Get<engine.behave.components.Behavior>().Provider?.GetType() != carType) continue;
            ++cars;
            // Well above the hit threshold, so the rule - not a slow car - decides.
            if (nogame.modules.playerhover.DriveCarCollisionsController.SpeedOf(_engine, e) < CarHitsWalkerMinSpeedForTest) continue;
            float d = Vector3.Distance(e.Get<Transform3ToWorld>().Matrix.Translation, player);
            if (d < bestDistance) { best = e; bestDistance = d; }
        }
        if (best == default)
        {
            // Traffic needs a moment to spawn after the game starts.
            if (waited < 30) { _after(1f, () => _inFrontOfCar(tries, waited + 1)); return; }
            _fail($"{InFrontOfCar}: no car moving at {CarHitsWalkerMinSpeedForTest} m/s or more within 150 m after {waited} s ({cars} cars)");
            return;
        }
        // Which way it drives: where it is a moment later.
        var car = best;
        var was = car.Get<Transform3ToWorld>().Matrix.Translation;
        _after(0.25f, () =>
        {
            if (!car.IsAlive || !car.Has<Transform3ToWorld>()) { _inFrontOfCar(tries + 1, 0); return; }
            var now = car.Get<Transform3ToWorld>().Matrix.Translation;
            var dir = (now - was) with { Y = 0f };
            if (dir.LengthSquared() < 1e-4f) { _inFrontOfCar(tries + 1, 0); return; }
            var stand = now + Vector3.Normalize(dir) * 4f;
            int before = TaleNarrationBindings.TryGetGameState()?.Health ?? 0;
            if (!_putPlayerAt(stand, out var why)) { _fail($"{InFrontOfCar}: {why}"); return; }
            float speed = nogame.modules.playerhover.DriveCarCollisionsController.SpeedOf(_engine, car);
            Trace(_dcVerbs, $"{InFrontOfCar} try {tries + 1}: 4 m ahead of a car at {speed:F1} m/s ({now} -> {stand}), health {before}.");
            _after(2.5f, () =>
            {
                int after = TaleNarrationBindings.TryGetGameState()?.Health ?? before;
                if (after < before) { _push(HitByCar, after.ToString()); return; }
                if (tries + 1 < InFrontOfCarTries) { _inFrontOfCar(tries + 1, 0); return; }
                _fail($"{InFrontOfCar}: no car hit the walker in {InFrontOfCarTries} tries (health {after})");
            });
        });
    }

    /** A car this fast or faster is put in front of: it is above CarHitsWalker.MinSpeed on arrival. */
    private const float CarHitsWalkerMinSpeedForTest = 2f * nogame.modules.playerhover.CarHitsWalker.MinSpeed;


    /** KAR-598: the &lt;map&gt; key's event; Scene._toggleMap pushes the same. */
    private void _onToggleMap()
    {
        _push("nogame.modules.map.toggleMap", null);
        _push(MapToggled, "");
    }


    private void _onTraffic(string code)
    {
        if (code != "off")
        {
            _fail($"{Traffic}: '{code}' - only 'off' is known");
            return;
        }
        // No new cars: the spawner re-reads these on change (car3.SpawnOperator._onCarsPropertiesChanged).
        engine.Props.Set("nogame.characters.car3.carsPerStreetPoint", 0f);
        engine.Props.Set("nogame.characters.car3.minCarsFactor", 0f);
        engine.Props.Set("nogame.characters.car3.maxCarsFactor", 0f);
        int removed = _terminateTrafficCars();
        /*
         * KAR-597: and it stays off. A spawn already in flight (SpawnOperator.SpawnCharacter awaits
         * the car's creation, then queues its setup) or one started before the spawner read the new
         * densities still lands after this sweep - a stopped car3 beside a fighter ended a scripted
         * fight as a crash. Sweep again every TrafficSweepSeconds for the rest of the run.
         */
        if (!_trafficOff)
        {
            _trafficOff = true;
            _after(TrafficSweepSeconds, _sweepTraffic);
        }
        _push(TrafficStopped, removed.ToString());
    }


    private bool _trafficOff;
    private int _lateCarsSwept;
    /** Cars already handed to the operator: their removal runs in a cleanup action, maybe after the next sweep. */
    private readonly HashSet<Entity> _carsTerminated = new();
    private const float TrafficSweepSeconds = 0.5f;


    private void _sweepTraffic()
    {
        int late = _terminateTrafficCars();
        if (late > 0)
        {
            _lateCarsSwept += late;
            Trace(_dcVerbs, $"{Traffic}: {late} car(s) appeared after traffic went off - removed ({_lateCarsSwept} so far).");
        }
        _after(TrafficSweepSeconds, _sweepTraffic);
    }


    /** Terminate every living NPC traffic car through its spawn operator (which keeps its counts right). */
    private int _terminateTrafficCars()
    {
        var behaviorType = typeof(nogame.characters.car3.Behavior);
        if (!I.Get<engine.behave.SpawnController>().TryGetSpawnOperator(behaviorType, out var op)) return 0;
        var kills = new List<(engine.joyce.Index3, Entity)>();
        foreach (var e in _engine.GetEcsWorld().GetEntities()
                     .With<engine.behave.components.Behavior>().With<Transform3ToWorld>().AsEnumerable())
            if (e.IsAlive && e.Get<engine.behave.components.Behavior>().Provider?.GetType() == behaviorType
                && _carsTerminated.Add(e))
                kills.Add((engine.world.Fragment.PosToIndex3(e.Get<Transform3ToWorld>().Matrix.Translation), e));
        if (kills.Count > 0) op.TerminateCharacters(kills);
        return kills.Count;
    }


    private void _onProvoke(string selector) => _provoke(selector, 0f);


    /** KAR-547: NPCs move and materialise; a selector may match nothing now and something soon. */
    private const float ProvokeWaitSeconds = 10f;

    private void _provoke(string selector, float waited)
    {
        var pick = _pickForFight(string.IsNullOrEmpty(selector) ? "role:hustler" : selector, requireFighter: true);
        if (pick is not { } p)
        {
            if (waited < ProvokeWaitSeconds) { _after(1f, () => _provoke(selector, waited + 1f)); return; }
            _fail($"{Provoke}: no NPC of a fighting role ready to talk matches '{selector}' (or all are fighting / cooling down) after {ProvokeWaitSeconds} s; {_fightersSeen()}");
            return;
        }
        var tm = I.Get<TaleManager>();
        var at = p.E.Get<Transform3ToWorld>().Matrix.Translation;
        var player = TaleNarrationBindings.TryGetGameState()?.PlayerPosition ?? at;
        var away = _approachDirection(at, player, ProvokeDistance, p.E);
        // The grudge is given on arrival: given first, the NPC would act on it during the walk
        // and report its start before this reports Provoked (a script waiting for Provoked
        // would drop the start).
        _approached = p.E;   // the one test.player.punch aims at
        _approachedNpcId = p.Id;
        _walkTo(at + away * ProvokeDistance, at, () =>
        {
            tm.ApplyPlayerTrust(p.Npc, -1f, TaleNarrationBindings.GameNow());   // the one writer of Trust[-1]; clamps to 0
            p.Npc.Properties ??= new Dictionary<string, float>();
            p.Npc.Properties[ConfrontationRules.FactHitMe] = 1f;
            _pinFear(p.Npc);
            if (selector == "backed:make" && _readyMateOf(p.Npc, at) == null)
            {
                int mateId = _nearestReadyOther(p.Id, at);
                if (mateId >= 0 && tm.MoveNpcToGroup(mateId, p.Npc.GroupId))
                    Warning($"TestVerbsModule: {Provoke} backed:make - NPC {mateId} joined group {p.Npc.GroupId} of NPC {p.Id} (test state).");
            }
            _explainIfNoFight(p.Id, p.E, 5f);
            // backed: the mates' fear too - the test is about the rule, not their mood today.
            if (selector?.StartsWith("backed:") == true)
                foreach (var mateId in tm.GetGroupmates(p.Id))
                    if (tm.GetSchedule(mateId) is { } mate) _pinFear(mate);
            {
                var gsNow = TaleNarrationBindings.TryGetGameState();
                int same = 0;
                foreach (var (nid, _) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine)) if (nid == p.Id) ++same;
                var npcAt = p.E.IsAlive && p.E.Has<Transform3ToWorld>() ? p.E.Get<Transform3ToWorld>().Matrix.Translation : at;
                var playerAt = _engine.Player.Value.IsAlive && _engine.Player.Value.Has<Transform3ToWorld>()
                    ? _engine.Player.Value.Get<Transform3ToWorld>().Matrix.Translation : Vector3.Zero;
                Trace($"TestVerbsModule: {Provoke}: NPC {p.Id} provoked - it stands at {npcAt}, the player at {playerAt} "
                      + $"(game state {gsNow?.PlayerPosition}, entity {gsNow?.PlayerEntity}), {same} materialised entities carry its id.");
            }
            _push(Provoked, p.Id.ToString());
        });
    }


    /*
     * KAR-548: a provoked NPC that has not started its fight after <paramref name="seconds"/>
     * writes down everything T2 depends on - a CI failure that never reproduces locally then
     * explains itself.
     */
    private void _explainIfNoFight(int npcId, Entity e, float seconds)
    {
        _after(seconds, () =>
        {
            var tm = I.Get<TaleManager>();
            var now = TaleNarrationBindings.GameNow();
            // Fighting, or fought already (every end stamps the cooldown): nothing to explain.
            if (tm.Confrontations.IsActive(npcId) || tm.Confrontations.InCooldown(npcId, now)) return;
            var npc = tm.GetSchedule(npcId);
            var gameState = TaleNarrationBindings.TryGetGameState();
            string part = e.IsAlive && e.Has<engine.behave.components.Strategy>()
                && e.Get<engine.behave.components.Strategy>().EntityStrategy is nogame.characters.citizen.TaleEntityStrategy tes
                ? tes.ActivePartName : "(no TALE strategy)";
            float d = e.IsAlive && e.Has<Transform3ToWorld>() && gameState != null
                ? Vector3.Distance(e.Get<Transform3ToWorld>().Matrix.Translation, gameState.PlayerPosition) : -1f;
            Warning($"TestVerbsModule: NPC {npcId} holds a grudge but has not confronted the player after {seconds} s: "
                    + $"part {part}, distance {d:F1} m, alive {e.IsAlive}, holdsGrudge "
                    + $"{ConfrontationRules.HoldsGrudge(npc, I.Get<TaleManager>().FightStyleOf(npc))}, "
                    + $"fear {npc?.Properties?.GetValueOrDefault("fear"):F2}, trust {PlayerTrust.Get(npc):F2}, "
                    + $"cooldown {tm.Confrontations.InCooldown(npcId, now)}, fights {tm.Confrontations.ActiveCount}, "
                    + $"walkingUp {tm.Racket.WalkingUp}, session {TaleNarrationBindings.Session?.NpcId}, "
                    + $"mayStartTalking {I.Get<nogame.modules.story.Narration>().MayStartTalking()}, "
                    + $"player {gameState?.PlayerEntity}, knockedOut {nogame.modules.fight.KnockoutModule.IsKnockedOut}");
        });
    }


    /** KAR-569: hold the NPC a selector names outdoors, standing (test state, TestVerbs.Hold). */
    private void _onHold(string selector)
    {
        string resolved = selector != null && selector.StartsWith("npc:") ? selector : _resolveSelector(selector);
        if (resolved == null || !resolved.StartsWith("npc:") || !int.TryParse(resolved[4..], out int id))
        {
            _fail($"{Hold}: '{selector}' names no NPC");
            return;
        }
        foreach (var (nid, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (nid != id || !e.IsAlive || !e.Has<engine.behave.components.Strategy>()
                || e.Get<engine.behave.components.Strategy>().EntityStrategy is not nogame.characters.citizen.TaleEntityStrategy tes)
                continue;
            string was = $"{tes.ActivePartName}{(tes.IsIndoors ? ", indoors" : "")}";
            tes.HoldForTest(HoldSeconds);
            Trace(_dcVerbs, $"TestVerbsModule: {Hold}: NPC {id} held standing outdoors (it was in {was}).");
            _push(Held, id.ToString());
            return;
        }
        _fail($"{Hold}: NPC {id} is not materialised");
    }


    private Entity _approached;
    /** KAR-611: the approached NPC's id - kept when its entity is gone (a killed NPC's body is removed). */
    private int _approachedNpcId = -1;

    private static readonly Dc _dcVerbs = Dc.TaleEntity;

    private void _onPunch(string code)
    {
        // KAR-565: a selector such as "target" names the NPC ("npc:<id>"), as for the other verbs.
        if (code != null && !code.StartsWith("npc:")) code = _resolveSelector(code) ?? code;
        Entity target = _approached;
        if (code != null && code.StartsWith("npc:") && int.TryParse(code[4..], out int id))
            foreach (var (nid, e) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
                if (nid == id) target = e;
        var ePlayer = _engine.Player.Value;
        if (ePlayer.IsAlive && target.IsAlive && target.Has<Transform3ToWorld>() && ePlayer.Has<engine.joyce.components.Transform3>())
        {
            var face = (target.Get<Transform3ToWorld>().Matrix.Translation - ePlayer.Get<engine.joyce.components.Transform3>().Position) with { Y = 0f };
            if (face.LengthSquared() > 1e-6f)
                I.Get<engine.joyce.TransformApi>().SetRotation(ePlayer, Quaternion.CreateFromRotationMatrix(
                    Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(face), Vector3.UnitY)));
        }
        // Listen on the NPC's hit path for whether a punch landed.
        int hits = 0;
        string hitPath = target.IsAlive ? nogame.characters.citizen.EntityStrategy.HitEventPath(target) : null;
        // In a fight the punch is judged logically (tale.confront.hit); the router's Hit, which the
        // fight ignores, must not count as landed then - or the verb would not try again.
        int targetId = target.IsAlive && target.Has<engine.tale.components.TaleNpcId>()
            ? target.Get<engine.tale.components.TaleNpcId>().NpcId : -1;
        string npcPrefix = targetId >= 0 ? targetId + ":" : null;
        // Fighting already when the punch was thrown? (The punch that STARTS a fight - T1 - comes
        // as a router Hit and counts.)
        bool fightingBefore = targetId >= 0 && I.TryGet<TaleManager>()?.Confrontations.IsActive(targetId) == true;
        Action<engine.news.Event> onHit = _ => { if (!fightingBefore) ++hits; };
        Action<engine.news.Event> onLogicalHit = ev => { if (npcPrefix != null && ev.Code?.StartsWith(npcPrefix) == true) ++hits; };
        I.Get<engine.news.SubscriptionManager>().Subscribe(nogame.characters.citizen.ConfrontEvents.Hit, onLogicalHit);
        if (hitPath != null) I.Get<engine.news.SubscriptionManager>().Subscribe(hitPath, onHit);
        int tries = 0, thrown = 0;
        Action<engine.news.Event> onThrown = _ => ++thrown;
        I.Get<engine.news.SubscriptionManager>().Subscribe(nogame.characters.citizen.ConfrontEvents.PlayerPunch, onThrown);
        void punchOnce()
        {
            ++tries;
            nogame.modules.fight.PlayerStaminaModule.RefillForTests();   // KAR-592: no script depends on stamina
            _push(engine.news.Event.INPUT_BUTTON_PRESSED, "<attack>");   // KAR-586: the attack action, as any bound control emits it
            _after(0.2f, () =>
            {
                _push(engine.news.Event.INPUT_BUTTON_RELEASED, "<attack>");
                _after(0.4f, () =>
                {
                    // A fight that began after the first punch means it landed, however late the hit
                    // was reported (under load it can come after this window).
                    bool fightStarted = !fightingBefore && targetId >= 0
                        && I.TryGet<TaleManager>()?.Confrontations.IsActive(targetId) == true;
                    // KAR-560: a punch that registers nothing says why - not thrown, out of reach, or turned away.
                    if (DebugFilter.Is(_dcVerbs))
                    {
                        var p = _engine.Player.Value;
                        string geo = "no target";
                        if (p.IsAlive && target.IsAlive && p.Has<Transform3ToWorld>() && target.Has<Transform3ToWorld>())
                        {
                            var pm = p.Get<Transform3ToWorld>().Matrix;
                            var d = (target.Get<Transform3ToWorld>().Matrix.Translation - pm.Translation) with { Y = 0f };
                            var fwd = -new Vector3(pm.M31, 0f, pm.M33);
                            float cos = d.LengthSquared() > 1e-6f && fwd.LengthSquared() > 1e-6f
                                ? Vector3.Dot(Vector3.Normalize(d), Vector3.Normalize(fwd)) : float.NaN;
                            // KAR-569: an NPC hidden indoors has no behaviour - a contact reaches nothing.
                            geo = $"distance {d.Length():F2} m, facing cos {cos:F2}, target visible {target.Get<Transform3ToWorld>().IsVisible}, "
                                  + $"indoors {(target.Has<engine.behave.components.Strategy>() && target.Get<engine.behave.components.Strategy>().EntityStrategy is nogame.characters.citizen.TaleEntityStrategy ts && ts.IsIndoors)}, "
                                  + $"behaviour {(target.Has<engine.behave.components.Behavior>() ? target.Get<engine.behave.components.Behavior>().Provider?.GetType().Name : "none")}";
                        }
                        Trace(_dcVerbs, $"TestVerbsModule: {Punch} try {tries}: {thrown} punch(es) thrown, {hits} hit(s), fight started {fightStarted}; {geo}.");
                    }
                    if (hits == 0 && !fightStarted && tries < PunchTries && hitPath != null) { punchOnce(); return; }
                    if (hitPath != null) I.Get<engine.news.SubscriptionManager>().Unsubscribe(hitPath, onHit);
                    I.Get<engine.news.SubscriptionManager>().Unsubscribe(nogame.characters.citizen.ConfrontEvents.Hit, onLogicalHit);
                    I.Get<engine.news.SubscriptionManager>().Unsubscribe(nogame.characters.citizen.ConfrontEvents.PlayerPunch, onThrown);
                    _push(Punched, hits.ToString());
                });
            });
        }
        punchOnce();
    }


    /*
     * KAR-601: tap run as a player does; "strike" times the tap against the next wind-up. The
     * report waits for the dash to end and says how far it went.
     */
    private void _onDodge(string code)
    {
        var sm = I.Get<engine.news.SubscriptionManager>();
        bool started = false;
        Vector3 from = Vector3.Zero;
        Action<engine.news.Event> onDodge = null;
        onDodge = _ =>
        {
            if (started) return;
            started = true;
            var p = _engine.Player.Value;
            if (p.IsAlive && p.Has<engine.joyce.components.Transform3>())
                from = p.Get<engine.joyce.components.Transform3>().Position;
        };
        void tap()
        {
            nogame.modules.fight.PlayerStaminaModule.RefillForTests();   // KAR-592: no script depends on stamina
            sm.Subscribe(nogame.characters.citizen.ConfrontEvents.PlayerDodge, onDodge);
            _push(engine.news.Event.INPUT_BUTTON_PRESSED, "<run>");
            _after(DodgeTapSeconds, () =>
            {
                _push(engine.news.Event.INPUT_BUTTON_RELEASED, "<run>");
                // The dodge starts in the frame after the release; report once it ended.
                _after(nogame.modules.fight.Dodge.DashSeconds + 0.2f, () =>
                {
                    sm.Unsubscribe(nogame.characters.citizen.ConfrontEvents.PlayerDodge, onDodge);
                    if (!started) { _push(Dodged, "refused"); return; }
                    var p = _engine.Player.Value;
                    var to = p.IsAlive && p.Has<engine.joyce.components.Transform3>()
                        ? p.Get<engine.joyce.components.Transform3>().Position : from;
                    float moved = ((to - from) with { Y = 0f }).Length();
                    Trace(_dcVerbs, $"TestVerbsModule: {Dodge}: dashed {from} -> {to}, {moved:F2} m.");
                    _push(Dodged, moved.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                });
            });
        }

        if (code != "strike") { tap(); return; }

        // Tap so that the dodge starts DodgeLeadSeconds before the hit test (the release, one
        // frame later, starts it).
        float delay = ConfrontationRules.WindUpSeconds + ConfrontationRules.StrikeContactSeconds
                      - DodgeLeadSeconds - DodgeTapSeconds;
        bool seen = false;
        Action<engine.news.Event> onWindUp = null;
        onWindUp = _ =>
        {
            if (seen) return;
            seen = true;
            sm.Unsubscribe(nogame.characters.citizen.ConfrontEvents.WindUp, onWindUp);
            _after(delay, tap);
        };
        sm.Subscribe(nogame.characters.citizen.ConfrontEvents.WindUp, onWindUp);
        _after(DodgeWaitSeconds, () =>
        {
            if (seen) return;
            sm.Unsubscribe(nogame.characters.citizen.ConfrontEvents.WindUp, onWindUp);
            _fail($"{Dodge}: no strike wound up within {DodgeWaitSeconds} s");
        });
    }


    /*
     * KAR-602: press or release block as a player does; "parry" times the press against the next
     * wind-up.
     */
    private void _onBlock(string code)
    {
        switch (code)
        {
            case "on":
                nogame.modules.fight.PlayerStaminaModule.RefillForTests();   // KAR-592: no script depends on stamina
                _push(engine.news.Event.INPUT_BUTTON_PRESSED, "<block>");
                _whenGuard(true, 1f, () => _push(BlockIs, "on"));
                return;
            case "off":
                _push(engine.news.Event.INPUT_BUTTON_RELEASED, "<block>");
                _whenGuard(false, 1f, () => _push(BlockIs, "off"));
                return;
            case "parry":
                break;
            default:
                _fail($"{Block}: code must be on, off or parry, not '{code}'");
                return;
        }

        var sm = I.Get<engine.news.SubscriptionManager>();
        // The press is read in the next frame, which starts the block.
        float delay = ConfrontationRules.WindUpSeconds + ConfrontationRules.StrikeContactSeconds - ParryLeadSeconds;
        bool seen = false;
        Action<engine.news.Event> onWindUp = null;
        onWindUp = _ =>
        {
            if (seen) return;
            seen = true;
            sm.Unsubscribe(nogame.characters.citizen.ConfrontEvents.WindUp, onWindUp);
            _after(delay, () =>
            {
                nogame.modules.fight.PlayerStaminaModule.RefillForTests();
                _push(engine.news.Event.INPUT_BUTTON_PRESSED, "<block>");
                _after(ParryHoldSeconds, () =>
                {
                    _push(engine.news.Event.INPUT_BUTTON_RELEASED, "<block>");
                    _push(BlockIs, "parry");
                });
            });
        };
        sm.Subscribe(nogame.characters.citizen.ConfrontEvents.WindUp, onWindUp);
        _after(DodgeWaitSeconds, () =>
        {
            if (seen) return;
            sm.Unsubscribe(nogame.characters.citizen.ConfrontEvents.WindUp, onWindUp);
            _fail($"{Block}: no strike wound up within {DodgeWaitSeconds} s");
        });
    }


    /*
     * KAR-604: press or release an on-screen button as a finger does - through the button's own
     * click factory, so the event is the one the button makes.
     */
    private void _onTouchButton(string code)
    {
        int colon = code?.LastIndexOf(':') ?? -1;
        string tag = colon > 0 ? code[..colon] : "";
        string how = colon > 0 ? code[(colon + 1)..] : "";
        if (how != "down" && how != "up")
        {
            _fail($"{TouchButton}: code must be '<texture>:down' or ':up', not '{code}'");
            return;
        }
        var button = _engine.GetEcsWorld().GetEntities()
            .With<engine.behave.components.Clickable>()
            .With<engine.joyce.components.EntityName>().AsEnumerable()
            .FirstOrDefault(e => e.Get<engine.joyce.components.EntityName>().Name == tag);
        if (!button.IsAlive)
        {
            _fail($"{TouchButton}: no on-screen button '{tag}' (touch on? {nogame.modules.fight.CombatTouch.IsTouch()})");
            return;
        }
        var factory = button.Get<engine.behave.components.Clickable>().ClickEventFactory;
        var finger = new engine.news.Event(how == "down"
            ? engine.news.Event.INPUT_FINGER_PRESSED : engine.news.Event.INPUT_FINGER_RELEASED, "");
        var cev = factory?.Invoke(button, finger, Vector2.Zero);
        if (cev == null)
        {
            _fail($"{TouchButton}: the button '{tag}' makes no event");
            return;
        }
        if (how == "down") nogame.modules.fight.PlayerStaminaModule.RefillForTests();   // KAR-592
        I.Get<engine.news.EventQueue>().Push(cev);
        _push(TouchButtonIs, $"{cev.Type}:{cev.Code}");
    }


    /* KAR-603: press lock-on as a player does; report once it took effect. */
    private void _onLockOn()
    {
        int before = nogame.modules.fight.PlayerLockOn.TargetId;
        _push(engine.news.Event.INPUT_BUTTON_PRESSED, "<lockon>");
        _after(0.1f, () =>
        {
            _push(engine.news.Event.INPUT_BUTTON_RELEASED, "<lockon>");
            _whenLocked(before, LockOnWaitSeconds);
        });
    }


    private void _whenLocked(int before, float seconds)
    {
        int target = nogame.modules.fight.PlayerLockOn.TargetId;
        var p = _engine.Player.Value;
        float facing = float.NaN;
        if (target >= 0 && nogame.modules.fight.PlayerLockOn.TargetPosition is { } at
            && p.IsAlive && p.Has<Transform3ToWorld>())
        {
            var m = p.Get<Transform3ToWorld>().Matrix;
            var to = (at - m.Translation) with { Y = 0f };
            var fwd = -new Vector3(m.M31, 0f, m.M33);
            if (to.LengthSquared() > 1e-6f && fwd.LengthSquared() > 1e-6f)
                facing = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(to), Vector3.Normalize(fwd)), -1f, 1f)) * 180f / MathF.PI;
        }
        int marked = nogame.modules.fight.FightHudModule.Current?.MarkedNpcId ?? -1;
        if (target < 0 && before >= 0) { _push(LockedOn, "off"); return; }
        if (target >= 0 && target != before && facing <= LockOnFacingDegrees && marked == target)
        {
            _push(LockedOn, target.ToString());
            return;
        }
        if (seconds <= 0f)
        {
            if (target < 0 && before < 0) { _push(LockedOn, "off"); return; }
            _fail($"{LockOn}: target {target} (before {before}), facing it {facing:F0} deg (want <= {LockOnFacingDegrees}), HUD marks {marked}");
            return;
        }
        _after(0.05f, () => _whenLocked(before, seconds - 0.05f));
    }


    /** KAR-602: run <paramref name="then"/> once the player's guard is up (or down), or fail. */
    private void _whenGuard(bool up, float seconds, Action then)
    {
        if (nogame.modules.fight.PlayerGuard.BlockingFor >= 0f == up) { then(); return; }
        if (seconds <= 0f)
        {
            _fail($"{Block}: the guard is still {(up ? "down" : "up")} - walking {TaleNarrationBindings.TryGetGameState()?.PlayerEntity == 1}");
            return;
        }
        _after(0.05f, () => _whenGuard(up, seconds - 0.05f, then));
    }


    /** Run <paramref name="action"/> after <paramref name="seconds"/> of logical frames. */
    private void _after(float seconds, Action action)
    {
        float t = 0f;
        EventHandler<float> h = null;
        h = (_, dt) =>
        {
            t += dt;
            if (t < seconds) return;
            _engine.OnLogicalFrame -= h;
            try { action(); }
            catch (Exception e) { _fail($"test verb: {e.Message}"); }
        };
        _engine.OnLogicalFrame += h;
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

        var gameState = TaleNarrationBindings.TryGetGameState();
        if (gameState?.PlayerEntity != 1)
        {
            // The ship is a dynamic body: placing it is enough (the lift arrives that way).
            if (!_putPlayerAt(at, out var reason)) _fail($"{Arrive}: {reason}");
            return;
        }

        /*
         * KAR-538: on foot, walk in as a player does - put the walker WalkInDistance before the
         * goal and move it to the centre over WalkInFrames frames. A walker placed onto the goal
         * stands genuinely still since KAR-536 (a stopped kinematic body rests instead of
         * drifting), and in CI its contact with the goal's sensor never came; moving, it has a
         * velocity like any arriving player.
         */
        var path = WalkInPath(gameState.PlayerPosition, at, WalkInDistance, WalkInFrames);
        if (!_putPlayerAt(path[0], out var why))
        {
            _fail($"{Arrive}: {why}");
            return;
        }
        int step = 1;
        EventHandler<float> walk = null;
        walk = (_, _) =>
        {
            if (step >= path.Count || !_putPlayerAt(path[step], out _))
            {
                _engine.OnLogicalFrame -= walk;
                return;
            }
            ++step;
        };
        _engine.OnLogicalFrame += walk;
    }
}
