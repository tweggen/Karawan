### KAR-588: a fight is an encounter - gang and police backup, attack tokens (2026-12-16)

**Why:**
- Combat W2b of `docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md` (§3.4). The owner (2026-12-16)
  asked to prepare fights that involve other gang and police members.
- Until now a fight was one NPC's affair. Groupmates were called through a fixed rule, and nothing
  knew the fight as a whole.

**Change:**
- `engine.tale.FightEncounter` is the fight as a whole. It holds:
  - the participants, each with a side (against the player) and a role (`Lead`, `Backup`);
  - the target, the start time and the end reason (the last participant's);
  - the attack tokens: at most 2 participants strike at once.
- `ConfrontationBook` is renamed `FightBook` and owns the one encounter that runs. Joining takes the
  encounter's id, so a call from a fight that has ended joins nothing.
- `IFightJoinPolicy` is chosen like the fight style, group type first, then role
  (`FightJoinPolicies.For`, `TaleManager.JoinPolicyOf`):
  - `GangBackup`: S4b's T3 rule, moved. Groupmates within 25 m join while the player's standing with
    the group is at most -0.3 and the mate's fear is at most the ceiling. As before, it holds for
    every grouped NPC that is not police.
  - `PoliceBackup` (new): every officer within 40 m, whatever its group, and the lead's own unit.
    They always join: neither fear nor standing stops them (D2).
  - `MaxBackups` (2) is a field of the policy.
- The lead calls the backups. The backup event is now `backup:<encounter id>`, and the joining NPC
  enters its own `FightStrategy` as a backup.
- `ConfrontBehavior` takes an attack token before each strike and releases it when the strike
  ends, is broken off by a punch, or the NPC goes down. Without a free token it holds its ground,
  facing the player.
- New event `tale.confront.joined` (`<npc>:<encounter>:<policy>`).

**Tests:**
- xUnit `FightEncounterTests`:
  - the policy choice;
  - both policies;
  - joining only the encounter that called;
  - no policy means no backup;
  - the tokens, also under 200 random interleavings: never more than 2 strike.
- `ConfrontationRulesTests` uses the book's new API.
- New game script `tale-police-backup`, in CI lane A. The approach selector `police:make` makes two
  nearby NPCs officers (declared test state). The player punches one, and the other joins the same
  encounter as a police backup. With police backup turned off, the script fails.
- `tale-confront` part 4 (gang backup) passes unchanged.
