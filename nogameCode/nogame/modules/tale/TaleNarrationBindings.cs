using System;
using System.Collections.Generic;
using builtin.tools;
using engine;
using engine.narration;
using engine.tale;
using static engine.Logger;

namespace nogame.modules.tale;

/// <summary>
/// Handles injection of TALE NPC properties into narration Props system.
/// Provides script resolution fallback.
/// Called from TaleConversationBehavior to manage NPC state during conversations.
/// </summary>
public static class TaleNarrationBindings
{
    private static readonly List<string> _injectedKeys = new();
    private static NpcSchedule? _currentSchedule;

    /// <summary>
    /// TALE S1-c: the running conversation, from BeginSession until its script
    /// ends (ClearNpcProps). Logical thread only.
    /// </summary>
    public static ConversationSession? Session { get; private set; }

    /// <summary>
    /// TALE S3-b: what the conversing NPC asks the player, found when the conversation starts
    /// (null: nothing). tale.request.accept takes it; ClearNpcProps drops it.
    /// </summary>
    public static PlayerOffer? CurrentOffer { get; private set; }


    /// <summary>TALE S3-b: a request quest runs, so no NPC asks for another (plan D4).</summary>
    public static bool PlayerHasRequestQuest()
    {
        try
        {
            var module = I.Get<ModuleFactory>().FindModule(typeof(nogame.quests.Request.RequestQuestModule), false)
                as nogame.quests.Request.RequestQuestModule;
            return module?.HasActiveQuest ?? false;
        }
        catch { return false; }
    }

    /// <summary>The game clock for interactions applied from here; set by TaleModule.</summary>
    public static Func<DateTime>? GameNowProvider { get; set; }

    public static DateTime GameNow()
    {
        try { return GameNowProvider?.Invoke() ?? global::nogame.GameState.GameT0; }
        catch { return global::nogame.GameState.GameT0; }
    }

    /// <summary>
    /// Placeholder for future narration event wiring.
    /// Event subscription is handled directly in TaleModule.OnModuleActivate().
    /// </summary>
    public static void Register()
    {
        Trace("TALE NARRATION BINDINGS: Registered");
    }

    /// <summary>
    /// Get the current NPC schedule being conversed with.
    /// Phase C4: Used by TaleModule to access schedule during post-conversation updates.
    /// </summary>
    public static NpcSchedule? GetCurrentSchedule()
    {
        return _currentSchedule;
    }

    /// <summary>
    /// Set the current NPC schedule (called during conversation setup).
    /// Phase C4: Internal-only via InjectNpcProps().
    /// </summary>
    internal static void SetCurrentSchedule(NpcSchedule? schedule)
    {
        _currentSchedule = schedule;
    }

    private static readonly StandingPublisher _standingPublisher = new();

    /// <summary>
    /// TALE S1-f: publish the player's standing level as props.player.standing
    /// (name) and props.player.standing_rank (0–3) — only when it changed.
    /// TaleModule publishes the player's cluster once a second; a conversation
    /// publishes its NPC's cluster when it starts. Logical thread.
    /// </summary>
    public static void PublishStanding(StandingReading reading)
    {
        if (!_standingPublisher.Changed(reading.Level)) return;
        Props.Set("player.standing", reading.Name);
        Props.Set("player.standing_rank", (float)(int)reading.Level);
        Trace($"TALE NARRATION BINDINGS: player standing now {reading.Name} ({reading.Inputs})");
    }


    /// <summary>TALE S1-c: a conversation with <paramref name="npcId"/> runs <paramref name="scriptName"/>.</summary>
    public static void BeginSession(int npcId, string scriptName)
    {
        Session = new ConversationSession(npcId, scriptName);
    }


    /// <summary>
    /// The player's cash, or null before autosave has a game state (its getter
    /// throws until then).
    /// </summary>
    public static global::nogame.GameState? TryGetGameState()
    {
        try { return I.Get<global::nogame.modules.AutoSave>().GameState; }
        catch { return null; }
    }


    /// <summary>
    /// TALE S1-c: refresh what an interaction inside the conversation changed,
    /// so later nodes of the same script see it: trust, met, wealth, cash.
    /// </summary>
    public static void RefreshPlayerProps(NpcSchedule? schedule)
    {
        if (schedule != null)
        {
            Props.Set("npc.met_player", PlayerTrust.Knows(schedule) ? "true" : "false");
            Props.Set("npc.trust_player", PlayerTrust.Get(schedule));
            Props.Set("npc.wealth", schedule.Properties?.GetValueOrDefault("wealth", 0.5f) ?? 0.5f);
        }
        Props.Set("player.cash", (float)(TryGetGameState()?.Cash ?? 0));
    }


    /// <summary>
    /// TALE S1-c: the player hit or rammed NPC <paramref name="npcId"/>. If it is
    /// the conversation partner, the conversation is cancelled by violence
    /// (no chat at its end), the action is applied, and the dialogue closes.
    /// Returns whether it was the partner. Logical thread.
    /// </summary>
    public static bool EndByViolence(int npcId, PlayerAction action, string reason)
    {
        try
        {
            if (!PlayerConversation.OnViolence(I.Get<TaleManager>(), Session, npcId, action, GameNow()))
                return false;
            Trace($"TALE NARRATION BINDINGS: conversation with NPC {npcId} ended by violence ({reason}, {action})");
            I.Get<global::nogame.modules.story.Narration>().CancelConversation();
            return true;
        }
        catch (Exception e)
        {
            Error($"TALE NARRATION BINDINGS: Exception ending conversation by violence: {e.Message}");
            return false;
        }
    }


    /// <summary>
    /// Inject TALE NPC properties into narration Props system.
    /// Called before conversation script starts.
    /// Properties are namespaced as "npc.{propertyName}" to avoid collisions.
    /// </summary>
    public static void InjectNpcProps(NpcSchedule schedule)
    {
        if (schedule == null)
        {
            Warning("TALE NARRATION BINDINGS: Schedule is null, cannot inject props");
            return;
        }

        try
        {
            // Clear previously injected keys
            _injectedKeys.Clear();

            // Core properties always injected
            Props.Set("npc.hunger", schedule.Properties.GetValueOrDefault("hunger", 0.5f));
            Props.Set("npc.anger", schedule.Properties.GetValueOrDefault("anger", 0.5f));
            Props.Set("npc.fatigue", schedule.Properties.GetValueOrDefault("fatigue", 0.5f));
            Props.Set("npc.health", schedule.Properties.GetValueOrDefault("health", 1f));
            Props.Set("npc.wealth", schedule.Properties.GetValueOrDefault("wealth", 0.5f));
            Props.Set("npc.happiness", schedule.Properties.GetValueOrDefault("happiness", 0.5f));
            Props.Set("npc.reputation", schedule.Properties.GetValueOrDefault("reputation", 0.5f));
            Props.Set("npc.morality", schedule.Properties.GetValueOrDefault("morality", 0.5f));
            Props.Set("npc.fear", schedule.Properties.GetValueOrDefault("fear", 0.5f));
            Props.Set("npc.role", schedule.Role ?? "unknown");

            // Phase C4: track current NPC schedule for post-conversation update
            SetCurrentSchedule(schedule);

            // Trust / relationship props
            schedule.Trust ??= new Dictionary<int, float>();
            bool hasMetPlayer = PlayerTrust.Knows(schedule);
            float trustForPlayer = PlayerTrust.Get(schedule);
            Props.Set("npc.met_player", hasMetPlayer ? "true" : "false");
            Props.Set("npc.trust_player", trustForPlayer);
            Props.Set("npc.group_id", (float)schedule.GroupId);
            Props.Set("player.cash", (float)(TryGetGameState()?.Cash ?? 0));

            // Phase E5: faction props from the runtime group table, so
            // dialogue can reference the NPC's group by name and type.
            bool hasGroup = false;
            string groupType = "none";
            string groupName = "";
            float groupSize = 0f;
            if (schedule.GroupId >= 0)
            {
                try
                {
                    var group = I.Get<TaleManager>().GetGroup(schedule.ClusterIndex, schedule.GroupId);
                    if (group != null)
                    {
                        hasGroup = true;
                        groupType = group.Type ?? "social";
                        groupName = group.Name ?? "";
                        groupSize = group.MemberIds?.Count ?? 0;
                    }
                }
                catch
                {
                    // TaleManager unavailable: leave the ungrouped defaults.
                }
            }
            Props.Set("npc.has_group", hasGroup ? "true" : "false");
            Props.Set("npc.group_type", groupType);
            Props.Set("npc.group_name", groupName);
            Props.Set("npc.group_size", groupSize);

            /*
             * TALE S4-e: the group's rival, by name, and whether the two are at war (tension at
             * the rival threshold), so a member can warn the player off.
             */
            string rivalName = "";
            bool atWar = false;
            if (hasGroup)
            {
                try
                {
                    var tm = I.Get<TaleManager>();
                    var own = tm.GroupView.Get(schedule.ClusterIndex, schedule.GroupId);
                    if (own != null && own.TopRivalId >= 0)
                    {
                        rivalName = tm.GetGroup(schedule.ClusterIndex, own.TopRivalId)?.Name ?? "";
                        atWar = own.HasRival && rivalName.Length > 0;
                    }
                }
                catch { /* TaleManager unavailable: no rival */ }
            }
            Props.Set("npc.group_rival_name", rivalName);
            Props.Set("npc.group_at_war", atWar ? "true" : "false");

            // TALE S1-e: what the NPC's group thinks of the player, and how many
            // other members know the player. 0 when ungrouped.
            var standing = GroupStanding.None;
            if (hasGroup)
            {
                try { standing = I.Get<TaleManager>().GetGroupStanding(schedule.NpcId); }
                catch { /* TaleManager unavailable: neutral */ }
            }
            Props.Set("npc.group_standing", standing.Standing);
            Props.Set("npc.group_known", (float)standing.Known);

            // TALE S4b T4 (KAR-548): the group's racket with the player, now (none when ungrouped).
            var racket = RacketStatus.None;
            if (hasGroup)
            {
                try { racket = I.Get<TaleManager>().GetGroupRacket(schedule.ClusterIndex, schedule.GroupId, GameNow()); }
                catch { /* TaleManager unavailable: none */ }
            }
            Props.Set("npc.group_racket", racket.ToString().ToLowerInvariant());
            _injectedKeys.Add("npc.group_racket");

            /*
             * TALE S2 (KAR-498): what the NPC has heard of the player, for every NPC - 0 without
             * a record - so a prop never keeps the previous NPC's value or ClearNpcProps' 0.5.
             */
            var heard = schedule.Hearsay;
            DateTime now = GameNow();
            bool present = heard != null && heard.IsPresentAt(now);
            Props.Set("npc.heard_player", present ? heard.Regard : 0f);
            Props.Set("npc.heard_weight", present ? heard.WeightAt(now) : 0f);
            _injectedKeys.Add("npc.heard_player");
            _injectedKeys.Add("npc.heard_weight");
            foreach (var fact in PlayerGossip.HeardFacts)
            {
                string key = "npc.heard_" + fact;
                Props.Set(key, present && heard.Has(fact) ? 1f : 0f);
                _injectedKeys.Add(key);
            }

            // TALE S1-f: dialogue reads the standing in the NPC's own cluster.
            try { PublishStanding(I.Get<TaleManager>().GetPlayerStanding(schedule.ClusterIndex, now)); }
            catch { /* TaleManager unavailable */ }

            // Track injected keys for cleanup
            _injectedKeys.AddRange(new[] {
                "npc.hunger", "npc.anger", "npc.fatigue", "npc.health",
                "npc.wealth", "npc.happiness", "npc.reputation", "npc.morality", "npc.fear",
                "npc.role", "npc.met_player", "npc.trust_player", "npc.group_id",
                "npc.has_group", "npc.group_type", "npc.group_name", "npc.group_size",
                "npc.group_standing", "npc.group_known", "npc.group_rival_name", "npc.group_at_war"
            });

            // Memory flags written by the tale.npc.remember event handler. Exposed to
            // narration scripts as props.npc.player_fact.{factName} == 1.
            if (schedule.Properties != null)
            {
                foreach (var kvp in schedule.Properties)
                {
                    if (!kvp.Key.StartsWith("player_fact.")) continue;
                    string propKey = "npc." + kvp.Key;
                    Props.Set(propKey, kvp.Value);
                    _injectedKeys.Add(propKey);
                }
            }

            // TALE S3-b: what this NPC would ask the player, unless a request quest already runs.
            bool busy = PlayerHasRequestQuest();
            PlayerOffer offer = null;
            if (!busy)
            {
                try { offer = I.Get<TaleManager>().FindPlayerOffer(schedule.NpcId, now); }
                catch (Exception e) { Warning($"TALE: finding a request for NPC {schedule.NpcId} failed: {e.Message}"); }
            }
            CurrentOffer = offer;
            Props.Set("npc.offer.type", offer?.Type ?? "");
            Props.Set("npc.offer.pickup", offer?.PickupPhrase ?? "");
            Props.Set("npc.offer.destination", offer?.DeliverPhrase ?? "");
            // KAR-514: what accepting would bring, shown on the accepting choice.
            string benefit = "";
            if (offer != null)
            {
                try { benefit = I.Get<TaleManager>().PlayerRequests.BenefitOf(offer, now); }
                catch (Exception e) { Warning($"TALE: the benefit of NPC {schedule.NpcId}'s request: {e.Message}"); }
            }
            Props.Set("npc.offer.benefit", benefit);
            // TALE S5-e (KAR-558): a take-sides ask names the rival and, for a paid one, the amount.
            string sideRival = "";
            if (offer is { IsTakeSides: true })
            {
                try { sideRival = I.Get<TaleManager>().GetGroup(schedule.ClusterIndex, offer.RivalGroupId)?.Name ?? ""; }
                catch (Exception e) { Warning($"TALE: the rival of NPC {schedule.NpcId}'s ask: {e.Message}"); }
            }
            Props.Set("npc.offer.rival_name", sideRival);
            Props.Set("npc.offer.amount", (float)(offer?.Amount ?? 0));
            // TALE S5-e3 (KAR-565): a fight names its target and where it is.
            bool fight = offer is { TargetNpcId: >= 0 };
            Props.Set("npc.offer.target_name", fight ? offer.PickupPhrase ?? "" : "");
            Props.Set("npc.offer.target_place", fight ? offer.DeliverPhrase ?? "" : "");
            _injectedKeys.Add("npc.offer.rival_name");
            _injectedKeys.Add("npc.offer.amount");
            _injectedKeys.Add("npc.offer.target_name");
            _injectedKeys.Add("npc.offer.target_place");
            Props.Set("player.has_delivery", busy ? "true" : "false");
            _injectedKeys.Add("npc.offer.type");
            _injectedKeys.Add("npc.offer.pickup");
            _injectedKeys.Add("npc.offer.destination");
            _injectedKeys.Add("npc.offer.benefit");

            /*
             * TALE S5-d (KAR-557): the NPC's generated name (owner D4) - it introduces itself on first
             * contact - and the rumour it would tell (plan §3.5c): a hook about someone the player
             * knows, named, with a place. The speaker stands beside the player, so the player's
             * position is where the place phrase is told from.
             */
            string name = "";
            var rumour = Rumour.None;
            try
            {
                var tm = I.Get<TaleManager>();
                name = tm.NameOf(schedule);
                var at = TryGetGameState()?.PlayerPosition ?? System.Numerics.Vector3.Zero;
                rumour = tm.RumourFor(schedule, at, now);
            }
            catch (Exception e) { Warning($"TALE: the name or rumour of NPC {schedule.NpcId}: {e.Message}"); }
            Props.Set("npc.name", name);
            Props.Set("npc.first_name", NpcNames.FirstName(name));
            Props.Set("npc.rumour.kind", rumour.Kind);
            Props.Set("npc.rumour.subject", rumour.Subject);
            Props.Set("npc.rumour.place", rumour.Place);
            Props.Set("npc.rumour.group", rumour.Group);
            _injectedKeys.AddRange(new[] { "npc.name", "npc.first_name", "npc.rumour.kind", "npc.rumour.subject",
                "npc.rumour.place", "npc.rumour.group" });
            if (!rumour.IsNone)
                Trace($"TALE NARRATION BINDINGS: NPC {schedule.NpcId} has a rumour: {rumour.Hook.Source} -> " +
                      $"'{rumour.Subject}' '{rumour.Place}' '{rumour.Group}'");

            Trace($"TALE NARRATION BINDINGS: Injected props for NPC {schedule.NpcId}");
        }
        catch (Exception e)
        {
            Error($"TALE NARRATION BINDINGS: Exception injecting props: {e.Message}");
        }
    }

    /// <summary>
    /// Clear all injected NPC properties by resetting them to defaults.
    /// Called after conversation script ends.
    /// Note: Props system doesn't support removal, so we reset to neutral values.
    /// </summary>
    public static void ClearNpcProps()
    {
        try
        {
            // Reset injected properties to neutral/default values
            // This prevents old NPC state from leaking into subsequent conversations
            foreach (var key in _injectedKeys)
            {
                if (key == "npc.role")
                {
                    Props.Set(key, "unknown");
                }
                else if (key == "npc.has_group")
                {
                    Props.Set(key, "false");
                }
                else if (key == "npc.group_type")
                {
                    Props.Set(key, "none");
                }
                else if (key == "npc.group_name" || key == "npc.group_rival_name")
                {
                    Props.Set(key, "");
                }
                else if (key == "npc.group_at_war")
                {
                    Props.Set(key, "false");
                }
                else if (key == "npc.group_racket")
                {
                    Props.Set(key, "none");
                }
                else if (key == "npc.group_size" || key == "npc.group_id")
                {
                    Props.Set(key, key == "npc.group_id" ? -1f : 0f);
                }
                else if (key == "npc.group_standing" || key == "npc.group_known")
                {
                    Props.Set(key, 0f); // S1-e: neutral is 0, not the 0.5 of normalised stats
                }
                else if (key.StartsWith("npc.player_fact."))
                {
                    Props.Set(key, 0f); // Memory flags are 0/1, not normalized stats
                }
                else if (key.StartsWith("npc.rumour.") || key == "npc.name" || key == "npc.first_name")
                {
                    Props.Set(key, ""); // TALE S5-d: no name, no rumour is the empty string
                }
                else if (key == "npc.offer.amount")
                {
                    Props.Set(key, 0f); // TALE S5-e: no paid ask is 0
                }
                else if (key.StartsWith("npc.offer."))
                {
                    Props.Set(key, ""); // TALE S3-b: no offer is the empty string
                }
                else if (key.StartsWith("npc.heard_"))
                {
                    Props.Set(key, 0f); // TALE S2: no hearsay is 0, never the 0.5 below
                }
                else
                {
                    Props.Set(key, 0.5f); // Neutral value for numeric props
                }
            }

            _injectedKeys.Clear();
            CurrentOffer = null;
            SetCurrentSchedule(null);
            Session = null;
            Trace("TALE NARRATION BINDINGS: Cleared NPC props");
        }
        catch (Exception e)
        {
            Error($"TALE NARRATION BINDINGS: Exception clearing props: {e.Message}");
        }
    }

    /// <summary>
    /// Resolve conversation script using 5-level fallback:
    /// 1. storylet.ConversationScript (explicit override)
    /// 2. tale.{storyletId} (auto-named by id)
    /// 3. First matching tale.tag.{tag} (from storylet tags)
    /// 4. tale.role.{role} (role-specific fallback)
    /// 5. tale.generic (unconditional catch-all)
    /// </summary>
    public static string ResolveScript(StoryletDefinition storylet, string role)
    {
        string script = ConversationScriptResolver.Resolve(storylet, role, ScriptExists);
        Trace($"TALE NARRATION BINDINGS: Resolved script {script} for storylet {storylet?.Id ?? "(none)"}, role {role}");
        return script;
    }


    private static bool ScriptExists(string scriptName)
    {
        try
        {
            return I.Get<NarrationManager>().HasScript(scriptName);
        }
        catch
        {
            return false;
        }
    }
}
