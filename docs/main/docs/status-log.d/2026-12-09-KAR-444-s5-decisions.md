### KAR-444: TALE S5 owner decisions; NPCs get names (2026-12-09)

The owner decided D1-D4 of `docs/tale/plans/proposed/TALE-S5-SURFACING.md`:
- **D1:** at most 3 opportunities surfaced within 100 m.
- **D2:** a latent NPC still asks when the player talks to it.
- **D3:** an NPC who knows the player walks up unasked at most once per 2 game hours, and the same
  NPC at most once per game day.
- **D4: TALE NPCs get generated names.** The recommendation was a description by role, place and
  group.

The plan gains §3.5d, as part of S5-d (KAR-557):
- the name is derived from the NPC's seed beside its model and is never saved;
- the first name fits the model's `man_`/`woman_` prefix;
- the model pick moves into one JoyceCode helper, so the debug pane and the game agree;
- the NPC introduces itself on first contact, with a line before `entry`.

Review of §3.5d: GREEN (Fable, round 4). D5 (taking sides, KAR-558) stays open.
